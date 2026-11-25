param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$sourceRoot=Split-Path $PSScriptRoot -Parent
$workspaceRoot=Split-Path $sourceRoot -Parent
$runId=[guid]::NewGuid().ToString('D')
$debugRoot=Join-Path $PSScriptRoot 'Debug'
$runRoot=Join-Path $debugRoot ('acceptance-'+$runId)
if($OutputDirectory) { $runRoot=[IO.Path]::GetFullPath($OutputDirectory) }
if(-not $runRoot.StartsWith([IO.Path]::GetFullPath($debugRoot)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Acceptance root must be under tests/Debug.' }
if(Test-Path -LiteralPath $runRoot) { throw 'Acceptance root must be new; existing data is never reused.' }
$inventory=@()
$definitions=@(
 @{kind='vscode';name='Code.exe';paths=@((Join-Path $env:LOCALAPPDATA 'Programs\Microsoft VS Code\Code.exe'),(Join-Path $env:ProgramFiles 'Microsoft VS Code\Code.exe'))},
 @{kind='chrome';name='chrome.exe';paths=@((Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'),(Join-Path ${env:ProgramFiles(x86)} 'Google\Chrome\Application\chrome.exe'))},
 @{kind='notepad';name='notepad++.exe';paths=@((Join-Path $env:ProgramFiles 'Notepad++\notepad++.exe'),(Join-Path ${env:ProgramFiles(x86)} 'Notepad++\notepad++.exe'))})
foreach($definition in $definitions) {
 $candidates=@($definition.paths)
 foreach($hive in @('HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths','HKLM:\Software\Microsoft\Windows\CurrentVersion\App Paths','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths')) {
  $key=Join-Path $hive $definition.name
  if(Test-Path -LiteralPath $key) { $value=(Get-Item -LiteralPath $key).GetValue(''); if($value){$candidates+= $value.Trim('"')} }
 }
 $found=$null
 foreach($candidate in $candidates | Select-Object -Unique) { try { if(Test-Path -LiteralPath $candidate -PathType Leaf -ErrorAction Stop) {$found=(Get-Item -LiteralPath $candidate);break} } catch {} }
 if($found) { $inventory+= [ordered]@{kind=$definition.kind;path=$found.FullName;sha256=(Get-FileHash -LiteralPath $found.FullName -Algorithm SHA256).Hash.ToLowerInvariant();version=$found.VersionInfo.FileVersion;status='PRESENT_NOT_EXECUTED'} }
 else { $inventory+= [ordered]@{kind=$definition.kind;path='';sha256='';version='';status='BLOCKED_INSTALLATION'} }
}
if(-not ('AcceptanceFileProof' -as [type])) {
Add-Type -TypeDefinition @"
using System;using System.Text;using System.Runtime.InteropServices;using Microsoft.Win32.SafeHandles;
public static class AcceptanceFileProof {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFileW(string p,uint a,uint s,IntPtr x,uint d,uint f,IntPtr t);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetFileInformationByHandle(SafeFileHandle h,[Out] byte[] data);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern uint GetFinalPathNameByHandleW(SafeFileHandle h,StringBuilder p,uint n,uint f);
 public static string Identity(string p,bool directory) {
  using(var h=CreateFileW(p,0,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
   if(h.IsInvalid)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
   var b=new byte[52];if(!GetFileInformationByHandle(h,b))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
   uint attrs=BitConverter.ToUInt32(b,0);if((attrs&0x400)!=0||((attrs&0x10)!=0)!=directory||(!directory&&BitConverter.ToUInt32(b,40)!=1))throw new InvalidOperationException("Linked or unexpected acceptance object");
   var path=new StringBuilder(32768);uint n=GetFinalPathNameByHandleW(h,path,32768,1);if(n==0||n>=32768)throw new InvalidOperationException("Unverifiable acceptance path");
   ulong id=((ulong)BitConverter.ToUInt32(b,44)<<32)|BitConverter.ToUInt32(b,48);
   return path.ToString().TrimEnd((char)92).ToUpperInvariant()+":"+id.ToString("X16");
  }
 }
}
"@
}
$workspaceProof=[AcceptanceFileProof]::Identity($workspaceRoot,$true)
$workspacePhysical=$workspaceProof.Substring(0,$workspaceProof.LastIndexOf(':'))
$debugProof=[AcceptanceFileProof]::Identity($debugRoot,$true)
$debugPhysical=$debugProof.Substring(0,$debugProof.LastIndexOf(':'))
if(-not $debugPhysical.StartsWith($workspacePhysical+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Debug escaped the physical project'}
New-Item -ItemType Directory -Path $runRoot | Out-Null
foreach($relative in @('A\project','A\profile','C\profile','C\npp-settings','C\docs','N\docs','N\settings','web','results')) {New-Item -ItemType Directory -Path (Join-Path $runRoot $relative) | Out-Null}
$project=Join-Path $runRoot 'A\project\Acceptance.code-workspace'
[IO.File]::WriteAllText($project,'{"folders":[{"path":"."}],"settings":{"window.restoreWindows":"none","security.workspace.trust.enabled":false}}',[Text.UTF8Encoding]::new($false))
$document=Join-Path $runRoot 'C\docs\acceptance.txt'
[IO.File]::WriteAllText($document,"WindowTabs acceptance fixture $runId`r`nNo user documents.",[Text.UTF8Encoding]::new($false))
$html=Join-Path $runRoot 'web\c.html'
$independent=Join-Path $runRoot 'N\docs\independent.txt'
[IO.File]::WriteAllText($independent,"Independent Notepad++ fixture $runId")
[IO.File]::WriteAllText($html,"<!doctype html><title>WT-C-$runId</title><h1>Local browser fixture</h1><p>$runId</p>",[Text.UTF8Encoding]::new($false))
$listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
try {
 $listener.Start()
 $port=([Net.IPEndPoint]$listener.LocalEndpoint).Port
} finally { $listener.Stop() }
if($port -lt 49152 -or $port -ge 65536){throw 'Windows did not allocate a valid dynamic loopback port'}
$targets=@(
 [ordered]@{key='A-code';workspace='A';kind='vscode';resource=$project;profile=(Join-Path $runRoot 'A\profile');title="Acceptance (Workspace) - Visual Studio Code"},
 [ordered]@{key='C-document';workspace='C';kind='notepad';resource=$document;profile=(Join-Path $runRoot 'C\npp-settings');title='acceptance.txt - Notepad++'},
 [ordered]@{key='C-browser';workspace='C';kind='chrome';resource="http://127.0.0.1:$port/c.html";profile=(Join-Path $runRoot 'C\profile');title="WT-C-$runId - Google Chrome"},
 [ordered]@{key='N-document';workspace='N';kind='notepad';resource=$independent;profile=(Join-Path $runRoot 'N\settings');title='independent.txt - Notepad++'})
$plan=[ordered]@{schema=1;runId=$runId;runRoot=$runRoot;preparedUtc=[DateTime]::UtcNow.ToString('o');approval='REQUIRED';scope='COMPANION_ADAPTERS_AND_SYNTHETIC_SENTINELS';port=$port;executables=$inventory;targets=$targets;blocked=@('Native ChatGPT/Codex desktop: no verified per-window launch receipt or chat targets','Terminal/Codex CLI: automatic receipt is verified synthetically but installed executable/session acceptance is outside this package');cases=@('seed','missing-slots','registry-recovery','cancel-close','merge-closed','restart','legacy','cleanup')}
$marker=Join-Path $runRoot '.acceptance-owner.txt'
$plan.independentCases=@('Code cold restore','Notepad shortcut ID after rename','repeat normal close','deleted shortcut ID')
$plan.explorerOnly=@('Explorer activation and startup/forwarding into the real WindowTabs process')
[IO.File]::WriteAllText($marker,$runId,[Text.UTF8Encoding]::new($false))
$plan.rootIdentity=[AcceptanceFileProof]::Identity($runRoot,$true)
$plan.assets=@()
foreach($asset in @($marker,$project,$document,$html,$independent)) {
 $plan.assets+= [ordered]@{path=$asset;sha256=(Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash.ToLowerInvariant();identity=[AcceptanceFileProof]::Identity($asset,$false);mutable=($asset -in @($document,$independent))}
}
$plan.supportFiles=@()
foreach($relative in @('Prepare-WorkspaceAcceptance.ps1','Start-WorkspaceAcceptance.ps1','WorkspaceAcceptanceSupport.fs','WorkspaceAcceptanceHost.fsx','TestHost.fsproj','Debug/WorkspaceAcceptanceHost.exe','Debug/WindowTabs.exe','Debug/Win32.dll','Debug/FSharp.Core.dll')) {
 $supportPath=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot $relative))
 if(-not(Test-Path -LiteralPath $supportPath -PathType Leaf)){throw 'Compile the acceptance host before preparing an executable plan.'}
 $plan.supportFiles+=[ordered]@{path=$supportPath;sha256=(Get-FileHash -LiteralPath $supportPath -Algorithm SHA256).Hash.ToLowerInvariant()}
}
$path=Join-Path $runRoot 'plan.json'
[IO.File]::WriteAllText($path,($plan | ConvertTo-Json -Depth 10),[Text.UTF8Encoding]::new($false))
$hash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
[pscustomobject]@{Plan=$path;Sha256=$hash;RunRoot=$runRoot;RealExecution='NOT_AUTHORIZED_NOT_RUN';Installations=$inventory} | ConvertTo-Json -Depth 6
