# Wazuh active response (Windows): restart service ที่อยู่ใน allowlist เท่านั้น
# ชื่อ service มาจาก parameters.extra_args[0]
# แปลงเป็น exe: Invoke-ps2exe .\restart-service.ps1 .\restart-service.exe
$ErrorActionPreference = 'Stop'
$allow = @('W3SVC', 'Spooler')     # ต้องตรงกับ allow_services ใน action-policy.json
$log = 'C:\Program Files (x86)\ossec-agent\active-response\active-responses.log'
try {
    $msg = [Console]::In.ReadLine() | ConvertFrom-Json
    if ($msg.command -ne 'add') { exit 0 }
    $svc = @($msg.parameters.extra_args)[0]
    if ($allow -notcontains $svc) { throw "service '$svc' ไม่อยู่ใน allowlist" }
    Restart-Service -Name $svc -Force
    Add-Content -Path $log -Value "$(Get-Date -Format s) restart-service: $svc restarted"
}
catch { Add-Content -Path $log -Value "$(Get-Date -Format s) restart-service: ERROR $($_.Exception.Message)"; exit 1 }
