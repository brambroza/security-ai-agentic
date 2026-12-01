# Wazuh active response (Windows): ตัดเครื่องออกจาก network
# ยกเว้น Wazuh manager (อ่านจาก ossec.conf) และ IP ใน isolate-allow.txt (บรรทัดละ 1 IP)
# แปลงเป็น exe: Invoke-ps2exe .\isolate.ps1 .\isolate.exe  แล้ววางที่ active-response\bin
$ErrorActionPreference = 'Stop'
$agentDir = 'C:\Program Files (x86)\ossec-agent'
$log = Join-Path $agentDir 'active-response\active-responses.log'
function Log([string]$m) { Add-Content -Path $log -Value "$(Get-Date -Format s) isolate: $m" }

try {
    $raw = [Console]::In.ReadLine()
    $msg = $raw | ConvertFrom-Json
    if ($msg.command -ne 'add') { exit 0 }

    # ossec.conf มีได้หลาย <ossec_config> จึงห่อด้วย root ก่อน parse
    [xml]$conf = '<root>' + (Get-Content (Join-Path $agentDir 'ossec.conf') -Raw) + '</root>'
    $allow = @()
    foreach ($addr in $conf.root.ossec_config.client.server.address) {
        if (-not $addr) { continue }
        $allow += [System.Net.Dns]::GetHostAddresses($addr) |
            Where-Object { $_.AddressFamily -eq 'InterNetwork' } | ForEach-Object { $_.IPAddressToString }
    }
    $extra = Join-Path $agentDir 'active-response\bin\isolate-allow.txt'
    if (Test-Path $extra) { $allow += Get-Content $extra | Where-Object { $_ -match '^\d+\.\d+\.\d+\.\d+$' } }
    if ($allow.Count -eq 0) { throw 'ไม่พบ IP ของ Wazuh manager จะไม่ isolate เพราะจะสั่งปลดไม่ได้' }

    function ToNum([string]$ip) { $b = [Net.IPAddress]::Parse($ip).GetAddressBytes(); [Array]::Reverse($b); [BitConverter]::ToUInt32($b, 0) }
    function ToIp([uint32]$n) { $b = [BitConverter]::GetBytes($n); [Array]::Reverse($b); (New-Object Net.IPAddress (,$b)).IPAddressToString }

    # สร้างช่วง IP ทั้งหมด "ยกเว้น" รายการที่อนุญาต
    $ranges = @(); [uint64]$start = 0
    foreach ($n in ($allow | ForEach-Object { ToNum $_ } | Sort-Object -Unique)) {
        if ($n -gt $start) { $ranges += "$(ToIp ([uint32]$start))-$(ToIp ([uint32]($n - 1)))" }
        $start = [uint64]$n + 1
    }
    if ($start -le [uint32]::MaxValue) { $ranges += "$(ToIp ([uint32]$start))-255.255.255.255" }
    $ranges += '::-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff'

    Set-NetFirewallProfile -All -Enabled True
    Remove-NetFirewallRule -Group 'WZ-ISOLATE' -ErrorAction SilentlyContinue
    New-NetFirewallRule -DisplayName 'WZ-ISOLATE-OUT' -Group 'WZ-ISOLATE' -Direction Outbound -Action Block -RemoteAddress $ranges | Out-Null
    New-NetFirewallRule -DisplayName 'WZ-ISOLATE-IN' -Group 'WZ-ISOLATE' -Direction Inbound -Action Block -RemoteAddress $ranges | Out-Null
    Log "isolated; allowed: $($allow -join ', ')"
}
catch { Log "ERROR $($_.Exception.Message)"; exit 1 }
