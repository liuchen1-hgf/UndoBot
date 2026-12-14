param([switch]$Test)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $fx 'csc.exe'
$refs = @('WPF\UIAutomationProvider.dll','WPF\UIAutomationTypes.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','WPF\WindowsBase.dll','System.Xaml.dll','System.Windows.Forms.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll') | ForEach-Object { '/r:' + (Join-Path $fx $_) }
$options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/resource:src\Window.xaml,window.xaml','/resource:test\sample.zip,demo.zip','src\Engine.cs','src\App.cs')
New-Item -Type Directory -Force bin | Out-Null
$options += @('src\Vault.cs','src\LibraryUI.cs','src\Manifest.cs','src\Maintenance.cs','src\Workbook.cs','src\Batch.cs','src\BatchUI.cs','/resource:src\Batch.xaml,batch.xaml','src\Delivery.cs','/resource:src\Assignment.xaml,assignment.xaml','src\AssignmentUI.cs','src\Home.cs','src\Assignment.cs','src\Handoff.cs','src\HandoffUI.cs','/resource:src\Handoff.xaml,handoff.xaml','/r:System.Xml.Linq.dll')
& $compiler /target:winexe /out:bin\UndoBot.exe @refs @options
if ($LASTEXITCODE) {throw 'Build failed'}
if ($Test) {
  & $compiler /target:exe /main:UndoBot.Tests /out:bin\Tests.exe @refs @options test\Tests.cs test\BatchTests.cs test\HandoffTests.cs test\TaskTests.cs
  if ($LASTEXITCODE) {throw 'Test build failed'}
  & $compiler /target:exe /main:UndoBot.Field /out:bin\Field.exe @refs @options test\Field.cs
  if ($LASTEXITCODE) {throw 'Scenario build failed'}
}
