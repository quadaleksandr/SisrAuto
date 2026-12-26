$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$icon = Join-Path $PSScriptRoot 'SisrAuto.ico'
$opts = @('/nologo', '/target:winexe', '/optimize+', '/codepage:65001', "/win32manifest:$PSScriptRoot\app.manifest", '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll', '/r:Microsoft.VisualBasic.dll', "/out:$PSScriptRoot\SisrAuto.exe")
if (Test-Path $icon) { $opts += "/win32icon:$icon" }
& $csc $opts "$PSScriptRoot\SisrAuto.cs" "$PSScriptRoot\Artwork.cs"
