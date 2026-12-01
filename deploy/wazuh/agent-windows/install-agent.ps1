# ติด Wazuh agent + Sysmon บน Windows (Run as Administrator)
#   .\install-agent.ps1 -Manager 10.0.0.10 -Group cust-abc -Version 4.x.x
param(
    [Parameter(Mandatory)] [string]$Manager,
    [Parameter(Mandatory)] [string]$Group,
    [Parameter(Mandatory)] [string]$Version,
    [string]$SysmonConfig = '.\sysmonconfig.xml'
)
$ErrorActionPreference = 'Stop'
$msi = Join-Path $env:TEMP 'wazuh-agent.msi'
Invoke-WebRequest -Uri "https://packages.wazuh.com/4.x/windows/wazuh-agent-$Version-1.msi" -OutFile $msi
Start-Process msiexec.exe -Wait -ArgumentList "/i `"$msi`" /q WAZUH_MANAGER=$Manager WAZUH_AGENT_GROUP=$Group WAZUH_AGENT_NAME=$env:COMPUTERNAME"

# Sysmon: ใช้ config จาก SwiftOnSecurity/sysmon-config หรือ olafhartong/sysmon-modular
# แล้วรวม sysmon-additions.xml เข้าไปก่อน (ดูหัวไฟล์นั้น)
if (Test-Path $SysmonConfig) { .\Sysmon64.exe -accepteula -i $SysmonConfig }

# PowerShell Script Block Logging (ใช้กับ rule 100111, 100112) ถ้ามี GPO อยู่แล้วให้ตั้งที่ GPO แทน
$sbl = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\PowerShell\ScriptBlockLogging'
New-Item -Path $sbl -Force | Out-Null
Set-ItemProperty -Path $sbl -Name EnableScriptBlockLogging -Value 1 -Type DWord

# active response scripts (แปลงเป็น exe ไว้แล้ว)
$bin = 'C:\Program Files (x86)\ossec-agent\active-response\bin'
foreach ($f in 'isolate.exe', 'unisolate.exe', 'restart-service.exe') { if (Test-Path $f) { Copy-Item $f $bin -Force } }

# โฟลเดอร์ไฟล์ล่อ (ชื่อขึ้นต้นด้วย ! ให้ถูกไล่ก่อนไฟล์จริง)
$canary = 'D:\Share\000_canary'
if (Test-Path 'D:\Share') {
    New-Item -ItemType Directory -Force -Path $canary | Out-Null
    foreach ($n in '!_payroll_2026.xlsx', '!_contracts.docx', '!_customer_list.csv') {
        $p = Join-Path $canary $n
        if (-not (Test-Path $p)) { Set-Content -Path $p -Value ('canary ' + [guid]::NewGuid()) }
    }
}
Start-Service WazuhSvc
Write-Host "Wazuh agent installed: manager=$Manager group=$Group"
