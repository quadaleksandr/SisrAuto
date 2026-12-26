// Marker covers: finds the game in the Steam store and sets its pictures on the shortcut through the Steam client API.
// Draws a simple cover if the store does not have the game.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

static class Artwork
{
    enum Asset { Capsule = 0, Hero = 1, Logo = 2, Header = 3 }   // ELibraryAssetType in the Steam client

    const string Cdn = "https://shared.steamstatic.com/";
    static readonly object Gate = new object();
    static readonly string Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "art");

    static Artwork()
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
        Directory.CreateDirectory(Folder);
    }

    // Returns the name of the game found in the store, or null if the cover was drawn.
    public static string Apply(int number, uint shortcutId, string title)
    {
        lock (Gate)
        {
            StoreGame game = title.Length > 0 ? StoreGame.Find(title) : null;
            string badge = "SISR " + number;
            string caption = title.Length > 0 ? title : L.T("No game assigned", "Игра не назначена");

            byte[] capsule = game == null ? null : game.Download("library_capsule_2x", "library_capsule");
            byte[] header = game == null ? null : game.Download("header_2x", "header");
            byte[] hero = game == null ? null : game.Download("library_hero_2x", "library_hero");
            byte[] logo = game == null ? null : game.DownloadLogo();
            byte[] icon = game == null ? null : game.DownloadIcon();

            using (SteamClientApi steam = new SteamClientApi())
            {
                steam.SetArt(shortcutId, (int)Asset.Capsule, capsule != null ? AddBadge(capsule, badge) : Draw(600, 900, caption, badge), "jpg");
                steam.SetArt(shortcutId, (int)Asset.Header, header != null ? AddBadge(header, badge) : Draw(920, 430, caption, badge), "jpg");
                steam.SetArt(shortcutId, (int)Asset.Hero, hero ?? Draw(1920, 620, null, null), "jpg");
                steam.SetArt(shortcutId, (int)Asset.Logo, logo, "png");
                steam.SetIcon(shortcutId, icon != null ? SaveIcon(number, icon) : "");
            }
            return game != null ? game.Name : null;
        }
    }

    static string SaveIcon(int number, byte[] data)
    {
        // A new name every time: Steam caches icons by path.
        foreach (string old in Directory.GetFiles(Folder, "icon" + number + "_*.png"))
            try { File.Delete(old); } catch (IOException) { }
        string path = Path.Combine(Folder, "icon" + number + "_" + DateTime.Now.Ticks + ".png");
        using (MemoryStream source = new MemoryStream(data))
        using (Image image = Image.FromStream(source)) image.Save(path, ImageFormat.Png);
        return path;
    }

    static byte[] AddBadge(byte[] data, string badge)
    {
        using (MemoryStream source = new MemoryStream(data))
        using (Image original = Image.FromStream(source))
        using (Bitmap canvas = new Bitmap(original.Width, original.Height, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Prepare(canvas))
            {
                g.DrawImage(original, 0, 0, canvas.Width, canvas.Height);
                DrawBadge(g, canvas.Size, badge);
            }
            return ToJpeg(canvas);
        }
    }

    static byte[] Draw(int width, int height, string caption, string badge)
    {
        using (Bitmap canvas = new Bitmap(width, height, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Prepare(canvas))
            {
                Rectangle area = new Rectangle(0, 0, width, height);
                using (LinearGradientBrush back = new LinearGradientBrush(area, Color.FromArgb(44, 62, 88), Color.FromArgb(16, 20, 28), 60f))
                    g.FillRectangle(back, area);
                if (caption != null)
                {
                    float size = Math.Min(width, height) / 9f;
                    using (Font font = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel))
                    using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(caption, font, Brushes.White, RectangleF.Inflate(area, -width / 12f, -height / 6f), center);
                }
                if (badge != null) DrawBadge(g, canvas.Size, badge);
            }
            return ToJpeg(canvas);
        }
    }

    static Graphics Prepare(Bitmap canvas)
    {
        Graphics g = Graphics.FromImage(canvas);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        return g;
    }

    static void DrawBadge(Graphics g, Size canvas, string text)
    {
        float unit = Math.Min(canvas.Width, canvas.Height);
        using (Font font = new Font("Segoe UI", unit * 0.075f, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            SizeF size = g.MeasureString(text, font);
            float margin = unit * 0.035f, pad = unit * 0.02f;
            RectangleF box = new RectangleF(margin, margin, size.Width + pad * 2, size.Height + pad);
            using (GraphicsPath path = new GraphicsPath())
            using (SolidBrush back = new SolidBrush(Color.FromArgb(215, 12, 16, 22)))
            {
                float d = box.Height * 0.5f;
                path.AddArc(box.Left, box.Top, d, d, 180, 90);
                path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
                path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
                path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(back, path);
            }
            g.DrawString(text, font, Brushes.White, box.Left + pad, box.Top + pad / 2);
        }
    }

    static byte[] ToJpeg(Image image)
    {
        ImageCodecInfo jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(), c => c.FormatID == ImageFormat.Jpeg.Guid);
        using (EncoderParameters options = new EncoderParameters(1))
        using (MemoryStream output = new MemoryStream())
        {
            options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 93L);
            image.Save(output, jpeg, options);
            return output.ToArray();
        }
    }

    sealed class StoreGame
    {
        public string Name;
        int appId;
        IDictionary<string, object> assets;

        public static StoreGame Find(string title)
        {
            string url = "https://store.steampowered.com/api/storesearch/?cc=us&l=english&term=" + Uri.EscapeDataString(title);
            IDictionary<string, object> found = (IDictionary<string, object>)Json.Parse(Encoding.UTF8.GetString(Get(url)));
            string wanted = Normalize(title);
            IDictionary<string, object> best = null;
            foreach (object entry in (IEnumerable)found["items"])
            {
                IDictionary<string, object> item = (IDictionary<string, object>)entry;
                string name = Normalize((string)item["name"]);
                if (name == wanted) { best = item; break; }
                // Partial match: "Forza Horizon 5" and "Forza Horizon 5 Premium".
                if (best == null && wanted.Length >= 4 && name.Length >= 4 && (name.StartsWith(wanted) || wanted.StartsWith(name))) best = item;
            }
            if (best == null) return null;

            StoreGame game = new StoreGame { Name = (string)best["name"], appId = Convert.ToInt32(best["id"]) };
            string query = "{\"ids\":[{\"appid\":" + game.appId + "}],\"context\":{\"language\":\"english\",\"country_code\":\"US\"},\"data_request\":{\"include_assets\":true}}";
            object answer = Json.Parse(Encoding.UTF8.GetString(Get("https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(query))));
            IDictionary<string, object> response = (IDictionary<string, object>)((IDictionary<string, object>)answer)["response"];
            foreach (object entry in (IEnumerable)response["store_items"])
            {
                object value;
                if (((IDictionary<string, object>)entry).TryGetValue("assets", out value)) game.assets = (IDictionary<string, object>)value;
            }
            return game.assets != null ? game : null;
        }

        static string Normalize(string s) { return Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{Nd}]", ""); }

        string AssetName(string key)
        {
            object value;
            return assets.TryGetValue(key, out value) ? value as string : null;
        }

        public byte[] Download(params string[] keys)
        {
            string format = AssetName("asset_url_format");
            foreach (string key in keys)
            {
                string file = AssetName(key);
                if (format == null || string.IsNullOrEmpty(file)) continue;
                byte[] data = TryGet(Cdn + "store_item_assets/" + format.Replace("${FILENAME}", file));
                if (data != null) return data;
            }
            return null;
        }

        public byte[] DownloadLogo() { return TryGet(Cdn + "store_item_assets/steam/apps/" + appId + "/logo.png"); }

        public byte[] DownloadIcon()
        {
            string hash = AssetName("community_icon");
            return string.IsNullOrEmpty(hash) ? null : TryGet(Cdn + "community_assets/images/apps/" + appId + "/" + hash + ".jpg");
        }

        // 404 = no such picture; other network errors go up so that the attempt is repeated.
        static byte[] TryGet(string url)
        {
            try { return Get(url); }
            catch (WebException e)
            {
                HttpWebResponse response = e.Response as HttpWebResponse;
                if (response != null && response.StatusCode == HttpStatusCode.NotFound) return null;
                throw;
            }
        }

        static byte[] Get(string url)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            using (WebResponse response = request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (MemoryStream output = new MemoryStream())
            {
                stream.CopyTo(output);
                return output.ToArray();
            }
        }
    }
}

static class Json
{
    static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    public static object Parse(string text) { return Serializer.DeserializeObject(text); }
    public static string Write(object value) { return Serializer.Serialize(value); }
}

// Calls SteamClient.* in the running client through the CEF debugging port (SISR needs and enables it too).
sealed class SteamClientApi : IDisposable
{
    readonly ClientWebSocket socket = new ClientWebSocket();
    readonly CancellationTokenSource timeout = new CancellationTokenSource(30000);
    int nextId;

    public SteamClientApi()
    {
        try
        {
            string list;
            using (WebClient web = new WebClient { Proxy = null, Encoding = Encoding.UTF8 }) list = web.DownloadString("http://localhost:8080/json");
            foreach (object entry in (IEnumerable)Json.Parse(list))
            {
                IDictionary<string, object> tab = (IDictionary<string, object>)entry;
                if ((string)tab["title"] != "SharedJSContext") continue;
                socket.ConnectAsync(new Uri((string)tab["webSocketDebuggerUrl"]), timeout.Token).GetAwaiter().GetResult();
                return;
            }
            throw new InvalidOperationException("Steam client is not ready");
        }
        catch { Dispose(); throw; }
    }

    public void SetArt(uint appId, int asset, byte[] data, string type)
    {
        string clear = "await SteamClient.Apps.ClearCustomArtworkForApp(" + appId + "," + asset + ");";
        string set = data == null ? "" :
            "await SteamClient.Apps.SetCustomArtworkForApp(" + appId + ",'" + Convert.ToBase64String(data) + "','" + type + "'," + asset + ");";
        Evaluate("(async()=>{" + clear + set + "})()");
    }

    // Reuses a shortcut with this name if Steam already has one (e.g. slots.ini was lost).
    public uint AddShortcut(string name, string exe)
    {
        exe = exe.Replace('\\', '/');
        string script = "(async()=>{const n=" + Json.Write(name) + ",wait=()=>new Promise(r=>setTimeout(r,400));"
            + "const old=appStore.allApps.find(a=>a.display_name===n);if(old)return old.appid;"
            + "const id=await SteamClient.Apps.AddShortcut(n," + Json.Write(exe) + "," + Json.Write(exe.Substring(0, exe.LastIndexOf('/'))) + ",'');"
            + "await wait();SteamClient.Apps.SetShortcutName(id,n);SteamClient.Apps.SetShortcutLaunchOptions(id,'');await wait();return id;})()";
        return Convert.ToUInt32(Evaluate(script));
    }

    // Checks the name first, so that only our own marker can ever be deleted.
    public void RemoveShortcut(uint appId, string name)
    {
        Evaluate("(async()=>{const a=appStore.allApps.find(a=>a.appid===" + appId + ");if(!a)return;"
            + "if(a.display_name!==" + Json.Write(name) + ")throw new Error('shortcut was renamed: '+a.display_name);"
            + "for(const t of [0,1,2,3])await SteamClient.Apps.ClearCustomArtworkForApp(" + appId + ",t);"
            + "SteamClient.Apps.RemoveShortcut(" + appId + ");})()");
    }

    public void SetIcon(uint appId, string path)
    {
        Evaluate("SteamClient.Apps.SetShortcutIcon(" + appId + "," + Json.Write(path) + ")");
    }

    object Evaluate(string expression)
    {
        int id = ++nextId;
        Dictionary<string, object> args = new Dictionary<string, object> { { "expression", expression }, { "awaitPromise", true }, { "returnByValue", true } };
        byte[] message = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { { "id", id }, { "method", "Runtime.evaluate" }, { "params", args } }));
        socket.SendAsync(new ArraySegment<byte>(message), WebSocketMessageType.Text, true, timeout.Token).GetAwaiter().GetResult();

        while (true)
        {
            IDictionary<string, object> reply = (IDictionary<string, object>)Json.Parse(Receive());
            object replyId;
            if (!reply.TryGetValue("id", out replyId) || Convert.ToInt32(replyId) != id) continue;
            object result;
            if (!reply.TryGetValue("result", out result) || ((IDictionary<string, object>)result).ContainsKey("exceptionDetails"))
                throw new InvalidOperationException("Steam: " + Json.Write(reply));
            object value;
            ((IDictionary<string, object>)((IDictionary<string, object>)result)["result"]).TryGetValue("value", out value);
            return value;
        }
    }

    string Receive()
    {
        byte[] buffer = new byte[16384];
        using (MemoryStream text = new MemoryStream())
        {
            WebSocketReceiveResult part;
            do
            {
                part = socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token).GetAwaiter().GetResult();
                if (part.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("Steam closed the connection");
                text.Write(buffer, 0, part.Count);
            } while (!part.EndOfMessage);
            return Encoding.UTF8.GetString(text.ToArray());
        }
    }

    public void Dispose() { socket.Dispose(); timeout.Dispose(); }
}
