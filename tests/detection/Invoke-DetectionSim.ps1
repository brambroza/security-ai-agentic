<#
.SYNOPSIS
  จำลองพฤติกรรม ransomware / spyware แบบปลอดภัย เพื่อทดสอบว่า rule ของ Wazuh ยิงครบ
.DESCRIPTION
  ไม่มีโค้ดอันตราย: ไม่เข้ารหัสไฟล์จริง ไม่อ่านรหัสผ่านจริง ไม่ส่งข้อมูลออก
  ทุกขั้นเก็บกวาดหลังทำ แต่ให้รันบน VM ใน lab ที่ทำ snapshot ไว้เท่านั้น

  หลังรันเสร็จ เอาเวลาที่พิมพ์ออกมาไปใช้กับ check-detections.py บน Wazuh manager
.EXAMPLE
  .\Invoke-DetectionSim.ps1 -Scenario all -WatchPath D:\Share -IUnderstandThisIsALab
#>
param(
    [ValidateSet('all', 'ransomware', 'spyware')] [string]$Scenario = 'all',
    [string]$WatchPath = 'D:\Share',
    [int]$PauseSeconds = 8,
    [switch]$IUnderstandThisIsALab
)
$ErrorActionPreference = 'Continue'
if (-not $IUnderstandThisIsALab) { throw 'ใช้ได้เฉพาะเครื่องใน lab: ใส่ -IUnderstandThisIsALab เพื่อยืนยัน' }
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) {
    throw 'ต้อง Run as Administrator'
}

$since = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
$work = Join-Path $env:TEMP 'wz_sim'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$results = @()

function Step([string]$Id, [string]$Text, [scriptblock]$Action) {
    Write-Host "[$Id] $Text" -ForegroundColor Cyan
    try { & $Action; $script:results += [pscustomobject]@{ Step = $Id; Ran = 'ok'; Note = '' } }
    catch { Write-Warning "[$Id] $($_.Exception.Message)"; $script:results += [pscustomobject]@{ Step = $Id; Ran = 'error'; Note = $_.Exception.Message } }
    Start-Sleep -Seconds $PauseSeconds
}

function Run-PS([string]$Code) {
    # รันใน powershell ตัวใหม่ เพื่อให้ Script Block Logging (4104) บันทึกข้อความโค้ด
    $enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($Code))
    & powershell.exe -NoProfile -NonInteractive -EncodedCommand $enc | Out-Null
}

if ($Scenario -in 'all', 'ransomware') {
    Step 'R1' 'rename ไฟล์ล่อ แล้วเปลี่ยนกลับ (100100)' {
        $canary = Join-Path $WatchPath '000_canary\!_payroll_2026.xlsx'
        if (-not (Test-Path $canary)) { throw "ไม่พบไฟล์ล่อ $canary (รัน install-agent.ps1 ก่อน)" }
        Rename-Item $canary '!_payroll_2026.xlsx.locked'
        Start-Sleep -Seconds 3
        Rename-Item "$canary.locked" '!_payroll_2026.xlsx'
    }
    Step 'R2' 'แก้ไฟล์ทดสอบ 60 ไฟล์ใน share (100101)' {
        $dir = Join-Path $WatchPath '_wz_sim'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        1..60 | ForEach-Object { Set-Content -Path (Join-Path $dir "doc_$_.txt") -Value "sample $_" }
        Start-Sleep -Seconds 5
        1..60 | ForEach-Object { Add-Content -Path (Join-Path $dir "doc_$_.txt") -Value 'encrypted-sim' }
        Start-Sleep -Seconds 5
        Remove-Item -Recurse -Force $dir
    }
    Step 'R3' 'vssadmin delete shadows กับ id ที่ไม่มีอยู่ (100102)' {
        & vssadmin.exe delete shadows /shadow='{00000000-0000-0000-0000-000000000000}' /quiet 2>$null | Out-Null
    }
    Step 'R4' 'sc.exe stop VSS (100103)' {
        & sc.exe stop VSS | Out-Null    # VSS เป็น service แบบ manual เริ่มเองเมื่อต้องใช้
    }
}

if ($Scenario -in 'all', 'spyware') {
    Step 'S1' 'สร้างไฟล์ Login Data ปลอมใน TEMP (100110)' {
        $d = Join-Path $work 'stealer'
        New-Item -ItemType Directory -Force -Path $d | Out-Null
        Set-Content -Path (Join-Path $d 'Login Data') -Value 'not a real credential store'
        Start-Sleep -Seconds 2
        Remove-Item -Recurse -Force $d
    }
    Step 'S2' 'เรียก GetAsyncKeyState 1 ครั้ง (100111)' {
        Run-PS @'
Add-Type -Namespace WzSim -Name Key -MemberDefinition '[DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);'
[void][WzSim.Key]::GetAsyncKeyState(0x41)
'@
    }
    Step 'S3' 'CopyFromScreen ขนาด 1x1 pixel (100112)' {
        Run-PS @'
Add-Type -AssemblyName System.Drawing
$b = New-Object System.Drawing.Bitmap 1, 1
$g = [System.Drawing.Graphics]::FromImage($b)
$g.CopyFromScreen(0, 0, 0, 0, $b.Size)
$g.Dispose(); $b.Dispose()
'@
    }
    Step 'S4' 'เขียน HKCU Run แล้วลบ (100113)' {
        $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        New-ItemProperty -Path $run -Name 'WzSimTest' -Value 'C:\Windows\System32\notepad.exe' -PropertyType String -Force | Out-Null
        Start-Sleep -Seconds 2
        Remove-ItemProperty -Path $run -Name 'WzSimTest'
    }
    Step 'S5' 'รัน whoami.exe ในชื่อ rclone.exe (100115)' {
        $fake = Join-Path $work 'rclone.exe'
        Copy-Item "$env:WINDIR\System32\whoami.exe" $fake -Force
        & $fake copy 'C:\wz-sim-nothing' 'remote:wz-sim' 2>$null | Out-Null
        Remove-Item $fake -Force
    }
}

Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
$results | Format-Table -AutoSize
Write-Host ''
Write-Host "เริ่มจำลองเมื่อ (UTC): $since" -ForegroundColor Green
Write-Host "บน Wazuh manager: python3 check-detections.py --since $since --agent $env:COMPUTERNAME --scenario $Scenario"
