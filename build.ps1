# Builds dist\FoodSplit.exe using the C# compiler that ships with Windows (.NET Framework 4.8).
# No Visual Studio or .NET SDK needed.
$ErrorActionPreference = 'Stop'
$root   = $PSScriptRoot
$csc    = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fx     = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refAsm = "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades"
$winmd  = "$env:WINDIR\System32\WinMetadata"

New-Item -ItemType Directory -Force "$root\dist" | Out-Null

$refs = @(
  'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
  "$refAsm\System.Runtime.dll", "$refAsm\System.Threading.Tasks.dll", "$refAsm\System.Runtime.InteropServices.WindowsRuntime.dll",
  "$refAsm\System.Runtime.InteropServices.dll", "$fx\System.Runtime.WindowsRuntime.dll",
  "$winmd\Windows.Foundation.winmd", "$winmd\Windows.Media.winmd", "$winmd\Windows.Graphics.winmd",
  "$winmd\Windows.Storage.winmd", "$winmd\Windows.Devices.winmd", "$winmd\Windows.Globalization.winmd"
) | ForEach-Object { "/reference:$_" }

& $csc /nologo /nowarn:1701 /target:winexe /optimize+ /platform:anycpu "/out:$root\dist\FoodSplit.exe" $refs "$root\src\FoodSplit.cs"
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built $root\dist\FoodSplit.exe"
