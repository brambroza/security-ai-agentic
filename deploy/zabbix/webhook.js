// Zabbix → Alerts → Media types → Create media type (Type: Webhook)
// Parameters:
//   url       = http://10.0.0.20:8080/alerts/zabbix
//   api_key   = <INGEST_API_KEY>
//   event_id  = {EVENT.ID}
//   host      = {HOST.HOST}
//   severity  = {EVENT.SEVERITY}
//   trigger   = {EVENT.NAME}
//   status    = {EVENT.STATUS}
//   value     = {ITEM.LASTVALUE}
// แล้วผูก media type นี้กับ user "actionsvc" และสร้าง Action ให้ส่งทั้ง problem และ recovery
var p = JSON.parse(value);
var req = new HttpRequest();
req.addHeader('Content-Type: application/json');
req.addHeader('X-Api-Key: ' + p.api_key);

var body = JSON.stringify({
  source: 'zabbix',
  event_id: p.event_id,
  host: p.host,
  severity: p.severity,
  trigger: p.trigger,
  status: p.status,
  value: p.value
});

var resp = req.post(p.url, body);
if (req.getStatus() !== 200) {
  throw 'actionsvc HTTP ' + req.getStatus() + ': ' + resp;
}
return 'OK';
