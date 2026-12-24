param([string]$Out='bin',[switch]$CoreOnly)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$target=(New-Item -ItemType Directory -Force -Path $Out).FullName
Copy-Item -LiteralPath 'terhon.ico','NativeWorker.py','Theme.xaml','Scrollbars.xaml' -Destination $target -Force
Get-ChildItem vendor -Filter '*.dll' | Copy-Item -Destination $target -Force
foreach ($file in ('ModulesPreload.js','ModulesHost.cjs','ChatMedia.py','BotCommands.py','AgentQueue.py','AgentWork.py','NativeServer.py','ReliableChat.py','Benchmark.py','Board.py','Scheduler.py','AntluneOrganism.py','AntluneFreeChoice.py','EdgeService.py','AntluneLab.py')) {
 if(Test-Path -LiteralPath $file){Copy-Item -LiteralPath $file -Destination $target -Force}
}
$refs=@('System','System.Core','System.Xml','System.Security','System.Xaml','System.Drawing','System.Web.Extensions','System.Windows.Forms','System.Net.Http','System.Runtime','System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime') | ForEach-Object { "/r:$_.dll" }
$refs+=@('PresentationFramework','PresentationCore','WindowsBase') | ForEach-Object { "/r:$fx\WPF\$_.dll" }
$refs+=@('Media','Storage','Foundation') | ForEach-Object { "/r:$env:SystemRoot\System32\WinMetadata\Windows.$_.winmd" }
$refs+=@('/r:System.Management.dll','/r:C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Speech\v4.0_4.0.0.0__31bf3856ad364e35\System.Speech.dll','/r:vendor\Microsoft.Web.WebView2.Core.dll','/r:vendor\Microsoft.Web.WebView2.Wpf.dll')
$inputs=Get-ChildItem -File -Filter '*.cs' | ForEach-Object {$_.FullName}
& "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /langversion:5 /win32icon:terhon.ico /win32manifest:app.manifest /main:TerhonNative.NativeApp "/out:$target\Terhon.Native.exe" @refs @inputs
if ($LASTEXITCODE) {throw 'Build failed'}
Write-Output "$target\Terhon.Native.exe"
