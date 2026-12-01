# Wazuh active response (Windows): ปลด isolate
# แปลงเป็น exe: Invoke-ps2exe .\unisolate.ps1 .\unisolate.exe
$ErrorActionPreference = 'Stop'
$log = 'C:\Program Files (x86)\ossec-agent\active-response\active-responses.log'
try {
    $msg = [Console]::In.ReadLine() | ConvertFrom-Json
    if ($msg.command -ne 'add') { exit 0 }
    Remove-NetFirewallRule -Group 'WZ-ISOLATE' -ErrorAction SilentlyContinue
    Add-Content -Path $log -Value "$(Get-Date -Format s) unisolate: done"
}
catch { Add-Content -Path $log -Value "$(Get-Date -Format s) unisolate: ERROR $($_.Exception.Message)"; exit 1 }
