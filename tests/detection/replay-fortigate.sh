#!/usr/bin/env bash
# ทดสอบ rule 100114 / 100116 ด้วย log FortiGate ตัวอย่าง ผ่าน wazuh-logtest (รันบน Wazuh manager)
#   sudo ./replay-fortigate.sh [fortigate-samples.log]
# ถ้าทุกบรรทัด MISS แปลว่า decoder ของ FortiGate ไม่ match: ดู Phase 2 ใน output ของ wazuh-logtest
set -u
samples="${1:-$(dirname "$0")/fortigate-samples.log}"
logtest=/var/ossec/bin/wazuh-logtest
fail=0; n=0
while IFS=$'\t' read -r expect line; do
  [[ -z "${expect}" || "${expect}" == \#* ]] && continue
  n=$((n + 1))
  out=$(printf '%s\n' "$line" | "$logtest" 2>&1)
  got=$(grep -oE "id: '1001[0-9]{2}'" <<<"$out" | grep -oE '[0-9]+' | tail -1)
  got="${got:-none}"
  if [[ "$got" == "$expect" ]]; then
    echo "PASS  expect=$expect got=$got"
  else
    echo "FAIL  expect=$expect got=$got"; fail=$((fail + 1))
  fi
done < "$samples"
echo "ผ่าน $((n - fail))/$n"
exit $(( fail > 0 ))
