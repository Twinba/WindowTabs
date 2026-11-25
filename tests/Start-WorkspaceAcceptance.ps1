param([string]$Plan,[switch]$ExecuteApprovedPlan,[string]$ApprovedPlanSha256,[switch]$CheckDesktopOnly)
$ErrorActionPreference='Stop'
function Assert-AcceptanceDesktop {
 if(-not ('WorkspaceAcceptanceDesktopProbe' -as [type])) {
 Add-Type -TypeDefinition @'
using System;using System.Text;using System.Runtime.InteropServices;
public static class WorkspaceAcceptanceDesktopProbe {
 [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
 [DllImport("user32.dll",SetLastError=true)] static extern IntPtr GetThreadDesktop(uint id);
 [DllImport("user32.dll",SetLastError=true)] static extern IntPtr GetProcessWindowStation();
 [DllImport("user32.dll",SetLastError=true)] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool GetUserObjectInformationW(IntPtr h,int index,StringBuilder data,int size,out uint needed);
 [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
 static string Name(IntPtr h) {
  if(h==IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
  var value=new StringBuilder(1024);uint needed;
  if(!GetUserObjectInformationW(h,2,value,value.Capacity*2,out needed)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
  return value.ToString();
 }
 public static string[] Observe() {
  var input=OpenInputDesktop(0,false,1);
  try{return new[]{Name(GetProcessWindowStation()),Name(GetThreadDesktop(GetCurrentThreadId())),Name(input)};}
  finally{if(input!=IntPtr.Zero)CloseDesktop(input);}
 }
}
'@
 }
 $observed=[WorkspaceAcceptanceDesktopProbe]::Observe()
 if(-not [Environment]::UserInteractive -or [Diagnostics.Process]::GetCurrentProcess().SessionId -le 0 -or $observed[0] -cne 'WinSta0' -or $observed[1] -cne 'Default' -or $observed[2] -cne $observed[1]) {
  throw ('DESKTOP_BLOCKED: station={0} thread={1} input={2}. Open PowerShell on your normal Windows desktop. No host started; no plan consumed.' -f $observed[0],$observed[1],$observed[2])
 }
}
if($CheckDesktopOnly) { Assert-AcceptanceDesktop; Write-Output 'DESKTOP_READY: WinSta0 / Default; no host started and no plan consumed.'; return }
if(-not $ExecuteApprovedPlan -or [string]::IsNullOrWhiteSpace($ApprovedPlanSha256)) { throw 'Real execution requires separate user approval and the exact approved plan hash.' }
if([string]::IsNullOrWhiteSpace($Plan)) { throw 'An exact approved plan path is required.' }
if((Get-FileHash -LiteralPath $Plan -Algorithm SHA256).Hash.ToLowerInvariant() -cne $ApprovedPlanSha256) { throw 'Plan differs from the approved plan.' }
$sourceRoot=Split-Path $PSScriptRoot -Parent
$workspaceRoot=Split-Path $sourceRoot -Parent
$proposal=Get-Content -LiteralPath $Plan -Raw -Encoding UTF8 | ConvertFrom-Json
foreach($file in $proposal.supportFiles) {
 if((Get-FileHash -LiteralPath $file.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $file.sha256){throw 'Reviewed acceptance support changed; prepare a new plan.'}
}
Assert-AcceptanceDesktop
Push-Location $sourceRoot
$prior=@{};foreach($key in @('WT_ACCEPTANCE_MODE','WT_ACCEPTANCE_PLAN','WT_ACCEPTANCE_APPROVED_SHA')) {$prior[$key]=[Environment]::GetEnvironmentVariable($key)}
try {
 $env:WT_ACCEPTANCE_MODE='REAL_APPROVED';$env:WT_ACCEPTANCE_PLAN=[IO.Path]::GetFullPath($Plan);$env:WT_ACCEPTANCE_APPROVED_SHA=$ApprovedPlanSha256
 foreach($directory in @($sourceRoot,$PSScriptRoot,(Join-Path $PSScriptRoot 'Debug'))) {
  if((Get-Item -LiteralPath $directory).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Use the canonical project/test directories for host diagnostics'}
 }
 $diagnosticId=[guid]::NewGuid().ToString('N')
 $stdout=Join-Path $PSScriptRoot ('Debug/acceptance-host-'+$diagnosticId+'.stdout.log')
 $stderr=Join-Path $PSScriptRoot ('Debug/acceptance-host-'+$diagnosticId+'.stderr.log')
 Write-Host "Host diagnostics: $stdout and $stderr"
 $hostProcess=Start-Process -FilePath (Join-Path $PSScriptRoot 'Debug\WorkspaceAcceptanceHost.exe') -WindowStyle Normal -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
 $hostHandle=$hostProcess.Handle
 $hostProcess.WaitForExit()
 if($hostProcess.ExitCode -ne 0){throw 'Acceptance host failed. Inspect run results; no application is terminated automatically.'}
 $events=Get-Content -LiteralPath (Join-Path $proposal.runRoot 'results/events.jsonl') -Encoding UTF8 | ForEach-Object {$_ | ConvertFrom-Json}
 $final=$events | Where-Object {$_.case -eq 'exit' -and $_.planHash -ceq $ApprovedPlanSha256} | Select-Object -Last 1
 if(-not $final -or $final.status -cne 'COMPANION_CYCLE_COMPLETED_NATIVE_SCENARIO_BLOCKED'){throw 'Acceptance INCOMPLETE or UNVERIFIED; process exit 0 is not a successful cycle.'}
 Write-Host 'Companion cycle completed. Native ChatGPT/Codex desktop remains blocked; Terminal/Codex CLI installed acceptance is outside this package.'
} finally { foreach($key in $prior.Keys){[Environment]::SetEnvironmentVariable($key,$prior[$key])};Pop-Location }
