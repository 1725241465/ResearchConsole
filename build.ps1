param([string]$OutputName='科研终端.exe')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
Add-Type -AssemblyName System.Drawing
$bitmap=[Drawing.Bitmap]::new(64,64)
$g=[Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode='AntiAlias'
$dark=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(16,27,43))
$rim=[Drawing.Pen]::new([Drawing.Color]::FromArgb(100,183,255),3)
$mint=[Drawing.Pen]::new([Drawing.Color]::FromArgb(100,229,178),5)
$g.FillRectangle($dark,3,7,58,50)
$g.DrawRectangle($rim,3,7,58,50)
$g.DrawLines($mint,[Drawing.Point[]]@([Drawing.Point]::new(14,20),[Drawing.Point]::new(27,32),[Drawing.Point]::new(14,44)))
$g.DrawLine($mint,32,44,49,44)
$icon=[Drawing.Icon]::FromHandle($bitmap.GetHicon())
$file=[IO.File]::Create((Join-Path $PSScriptRoot 'Console.ico'))
try {$icon.Save($file)} finally {$file.Dispose();$icon.Dispose();$g.Dispose();$bitmap.Dispose();$rim.Dispose();$mint.Dispose();$dark.Dispose()}
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
& "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32icon:Console.ico "/out:$OutputName" /reference:System.Web.Extensions.dll /reference:System.Xaml.dll "/reference:$fx\WPF\PresentationCore.dll" "/reference:$fx\WPF\PresentationFramework.dll" "/reference:$fx\WPF\WindowsBase.dll" Reader.cs History.cs Desktop.cs ConversationMap.cs MapLayout.cs
if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
Get-Item -LiteralPath $OutputName | Format-List FullName,Length



