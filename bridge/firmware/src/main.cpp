// Tread Bridge for the M5Stack AtomS3 Lite: keeps the Bluetooth link to a walking pad and passes its readings on to
// Tread over Wi-Fi, holding them in flash while Tread cannot be reached. See ../README.md.
//
// Three tasks: the pad (Bluetooth), the uplink (the WebSocket to Tread), and this one: Wi-Fi, the dashboard, the
// USB serial console, the spool's housekeeping, the light and the button.
#include <Arduino.h>
#include <ArduinoJson.h>
#include <ESPmDNS.h>
#include <WebServer.h>
#include <WiFi.h>

#include "common.h"
#include "dashboard.h"
#include "pad.h"
#include "spool.h"
#include "uplink.h"

namespace {

// Why the chip started: a crash or a watchdog shows here, and nowhere else once the log in RAM is gone.
const char* resetReason() {
  switch (esp_reset_reason()) {
    case ESP_RST_POWERON: return "power on";
    case ESP_RST_SW: return "restart";
    case ESP_RST_PANIC: return "crash";
    case ESP_RST_INT_WDT:
    case ESP_RST_TASK_WDT:
    case ESP_RST_WDT: return "watchdog";
    case ESP_RST_BROWNOUT: return "power dip";
    case ESP_RST_DEEPSLEEP: return "sleep";
    case ESP_RST_EXT: return "reset pin";
    default: return "unknown";
  }
}

constexpr int kLedPin = 35;     // the AtomS3 Lite's one RGB light
constexpr int kButtonPin = 41;  // its one button, low when pressed
constexpr uint32_t kApAfterMs = 30000;        // without Wi-Fi this long: the setup network comes up
constexpr uint32_t kApLingerMs = 120000;      // and stays this long after Wi-Fi is back
constexpr uint32_t kSetupModeMs = 600000;     // the button: the setup network for ten minutes
constexpr uint32_t kButtonHoldMs = 3000;

WebServer server(80);
String host = "tread-bridge";
String apSsid;
bool apOn = false;
bool staWasConnected = false;
bool mdnsOn = false;
bool clockWasSynced = false;
uint32_t staDownSinceMs = 0, staUpSinceMs = 0, lastStaTryMs = 0, setupUntilMs = 0;
uint32_t restartAtMs = 0;
uint32_t wifiSeen = 0;
String wifiSsidInUse, wifiPassInUse;
uint32_t buttonDownMs = 0;
bool buttonHandled = false;
// Why the last try at joining failed, as the radio's reason code; 0 when it did not.
volatile uint8_t wifiReason = 0;
uint8_t wifiReasonTold = 0;

const char* wifiProblem(uint8_t reason) {
  switch (reason) {
    case 0: return "";
    case WIFI_REASON_NO_AP_FOUND: return "The network is not in reach. The bridge only sees 2.4 GHz networks.";
    case WIFI_REASON_AUTH_FAIL:
    case WIFI_REASON_4WAY_HANDSHAKE_TIMEOUT:
    case WIFI_REASON_HANDSHAKE_TIMEOUT:
    case WIFI_REASON_MIC_FAILURE: return "The network refused the password.";
    case WIFI_REASON_AUTH_EXPIRE:
    case WIFI_REASON_ASSOC_EXPIRE: return "The network did not answer in time.";
    default: return "The network could not be joined.";
  }
}

// ---- state, as the dashboard and the serial console read it ----

String statusJson() {
  const Settings s = settings::get();
  const pad::Status p = pad::status();
  const uplink::Status u = uplink::status();
  JsonDocument doc;

  JsonObject device = doc["device"].to<JsonObject>();
  device["id"] = deviceId();
  device["name"] = s.name;
  device["fw"] = BRIDGE_FIRMWARE;
  device["uptimeS"] = millis() / 1000;
  device["startedAfter"] = resetReason();
  device["heap"] = ESP.getFreeHeap();
  device["clock"] = clk::synced();
  device["now"] = clk::synced() ? clk::nowMs() : 0;
  device["passwordSet"] = s.password.length() > 0;

  JsonObject wifi = doc["wifi"].to<JsonObject>();
  const bool up = WiFi.status() == WL_CONNECTED;
  wifi["ssid"] = s.wifiSsid;
  wifi["connected"] = up;
  wifi["ip"] = up ? WiFi.localIP().toString() : String("");
  wifi["rssi"] = up ? WiFi.RSSI() : 0;
  wifi["host"] = host;
  wifi["problem"] = up ? "" : wifiProblem(wifiReason);
  wifi["reason"] = up ? 0 : wifiReason;
  wifi["ap"] = apOn;
  wifi["apSsid"] = apSsid;

  JsonObject srv = doc["server"].to<JsonObject>();
  srv["url"] = s.serverUrl;
  srv["tokenSet"] = s.serverToken.length() > 0;
  srv["configured"] = u.configured;
  srv["connected"] = u.connected;
  srv["open"] = u.open;
  srv["problem"] = u.problem;
  srv["sent"] = u.sent;

  JsonObject pd = doc["pad"].to<JsonObject>();
  pd["addr"] = s.padAddr;
  pd["name"] = s.padName;
  pd["linked"] = p.linked;
  pd["problem"] = p.problem;
  pd["rssi"] = p.rssi;
  JsonObject info = pd["info"].to<JsonObject>();
  info["known"] = p.info.known;
  info["model"] = p.info.model;
  info["fw"] = p.info.firmware;
  info["maker"] = p.info.manufacturer;
  info["serial"] = p.info.serial;
  info["units"] = p.info.imperial ? "mph" : "km/h";
  info["minKmh"] = serialized(String(p.info.minKmh, 1));
  info["maxKmh"] = serialized(String(p.info.maxKmh, 1));
  info["stepKmh"] = serialized(String(p.info.stepKmh, 2));
  if (p.hasReading) {
    JsonObject r = pd["reading"].to<JsonObject>();
    r["state"] = p.latest.state & kStateMask;
    r["speedKmh"] = p.latest.speedCenti / 100.0;
    r["elapsedS"] = p.latest.elapsedS;
    r["distanceKm"] = p.latest.distanceM / 1000.0;
    r["energyKcal"] = p.latest.energyDeci / 10.0;
    r["steps"] = p.latest.steps;
    r["countdown"] = p.latest.countdown == kNoCountdown ? -1 : p.latest.countdown;
    r["ageMs"] = millis() - p.latestAtMs;
  } else {
    pd["reading"] = nullptr;
  }

  JsonObject sp = doc["spool"].to<JsonObject>();
  sp["pending"] = spool::pending();
  sp["onFlash"] = spool::onFlash();
  sp["dropped"] = spool::dropped();
  sp["oldestMs"] = spool::oldestPendingMs();

  JsonObject scan = doc["scan"].to<JsonObject>();
  scan["running"] = p.scanning;
  JsonArray found = scan["found"].to<JsonArray>();
  for (const pad::Found& f : pad::found()) {
    JsonObject item = found.add<JsonObject>();
    item["addr"] = f.addr;
    item["type"] = f.addrType;
    item["name"] = f.name;
    item["rssi"] = f.rssi;
    item["kind"] = f.kind;
  }

  doc["log"] = serialized(logbook::json());
  String out;
  serializeJson(doc, out);
  return out;
}

// ---- what can be changed, from the dashboard and from the serial console alike ----

bool isAddress(const String& text) {
  if (text.length() != 17) return false;
  for (int i = 0; i < 17; i++) {
    if (i % 3 == 2 ? text[i] != ':' : !isxdigit(static_cast<unsigned char>(text[i]))) return false;
  }
  return true;
}

// Returns the HTTP status; message is what to tell the person.
int run(const String& op, JsonVariantConst args, String& message) {
  Settings s = settings::get();
  if (op == "wifi") {
    const String ssid = args["ssid"] | "";
    const String pass = args["pass"] | "";
    if (ssid.length() == 0 || ssid.length() > 32) return message = "Give the network's name (up to 32 characters).", 400;
    if (pass.length() > 64 || (pass.length() > 0 && pass.length() < 8)) return message = "A Wi-Fi password has 8 to 64 characters.", 400;
    s.wifiSsid = ssid;
    s.wifiPass = pass;
    settings::put(s);
    message = "Joining " + ssid + ". If this page stops answering, find the bridge at http://" + host + ".local on that network.";
    return 200;
  }
  if (op == "server") {
    String url = args["url"] | "";
    const String token = args["token"] | "";
    url.trim();
    if (url.length() > 120) return message = "The address is too long.", 400;
    s.serverUrl = url;
    if (token.length() > 0) s.serverToken = token;
    if (url.length() == 0) s.serverToken = "";
    settings::put(s);
    message = url.length() == 0 ? "Tread's address was cleared." : s.serverToken.length() == 0 ? "Saved. The token is still missing." : "Saved.";
    return 200;
  }
  if (op == "scan") {
    pad::startScan();
    message = "Scanning for about six seconds.";
    return 200;
  }
  if (op == "pad") {
    String addr = args["addr"] | "";
    addr.toLowerCase();
    if (!isAddress(addr)) return message = "Give the treadmill's Bluetooth address, as aa:bb:cc:dd:ee:ff.", 400;
    const int type = args["type"] | 0;
    String name = args["name"] | "";
    if (name.length() == 0) name = "Treadmill";
    s.padAddr = addr;
    s.padAddrType = static_cast<uint8_t>(type == 1 ? 1 : 0);
    s.padName = name.substring(0, 32);
    settings::put(s);
    message = "Connecting to " + s.padName + ".";
    return 200;
  }
  if (op == "forget") {
    s.padAddr = "";
    s.padName = "";
    s.padAddrType = 0;
    settings::put(s);
    message = "The treadmill was let go.";
    return 200;
  }
  if (op == "device") {
    String name = args["name"] | s.name;
    name.trim();
    if (name.length() == 0 || name.length() > 32) return message = "Give the bridge a name of up to 32 characters.", 400;
    s.name = name;
    if (args["password"].is<const char*>()) {
      const String password = args["password"] | "";
      if (password.length() > 64) return message = "The password is too long.", 400;
      s.password = password;
    }
    settings::put(s);
    message = "Saved.";
    return 200;
  }
  if (op == "restart") {
    restartAtMs = millis() + 600;
    message = "Restarting.";
    return 200;
  }
  message = "The bridge does not know \"" + op + "\".";
  return 404;
}

// The networks in reach, each name once, strongest first (as the radio lists them). Takes a few seconds.
String wifiScanJson() {
  // A scan fails while the radio is busy trying to join: that is stopped first, and taken up again by tendWifi.
  int n = WiFi.scanNetworks();
  if (n < 0 && WiFi.status() != WL_CONNECTED) {
    WiFi.disconnect();
    delay(200);
    n = WiFi.scanNetworks();
  }
  if (n < 0) logbook::add("Wi-Fi: the scan failed (%d).", n);
  JsonDocument doc;
  JsonArray list = doc.to<JsonArray>();
  for (int i = 0; i < n; i++) {
    const String ssid = WiFi.SSID(i);
    bool seen = ssid.length() == 0;
    for (JsonObject known : list) seen = seen || known["ssid"] == ssid;
    if (seen) continue;
    JsonObject item = list.add<JsonObject>();
    item["ssid"] = ssid;
    item["rssi"] = WiFi.RSSI(i);
    item["channel"] = WiFi.channel(i);
    item["open"] = WiFi.encryptionType(i) == WIFI_AUTH_OPEN;
  }
  WiFi.scanDelete();
  String out;
  serializeJson(doc, out);
  return out;
}

// ---- the dashboard ----

bool allowed() {
  const Settings s = settings::get();
  if (s.password.length() == 0 || server.authenticate("admin", s.password.c_str())) return true;
  server.requestAuthentication(BASIC_AUTH, "Tread Bridge", "Sign in as admin with the bridge's password.");
  return false;
}

void sendJson(int code, const String& body) {
  server.sendHeader("Cache-Control", "no-store");
  server.send(code, "application/json", body);
}

void handleOp(const char* op) {
  if (!allowed()) return;
  // Another web page can make a browser post here, but not with this content type: that needs this page's leave.
  if (!server.header("Content-Type").startsWith("application/json")) {
    sendJson(415, "{\"message\":\"Send JSON (Content-Type: application/json).\"}");
    return;
  }
  JsonDocument args;
  deserializeJson(args, server.arg("plain"));
  String message;
  const int code = run(op, args.as<JsonVariantConst>(), message);
  sendJson(code, "{\"message\":\"" + jsonEscape(message) + "\"}");
}

void startServer() {
  static const char* const ops[] = {"wifi", "server", "scan", "pad", "forget", "device", "restart"};
  static const char* headers[] = {"Content-Type"};
  server.collectHeaders(headers, 1);
  server.on("/", HTTP_GET, [] {
    if (!allowed()) return;
    server.sendHeader("Cache-Control", "no-cache");
    server.send_P(200, "text/html; charset=utf-8", kDashboard);
  });
  server.on("/api/status", HTTP_GET, [] {
    if (allowed()) sendJson(200, statusJson());
  });
  server.on("/api/wifi/scan", HTTP_GET, [] {
    if (allowed()) sendJson(200, wifiScanJson());
  });
  for (const char* op : ops) {
    server.on(String("/api/") + op, HTTP_POST, [op] { handleOp(op); });
  }
  server.onNotFound([] { sendJson(404, "{\"message\":\"There is no such thing.\"}"); });
  server.begin();
}

// ---- the USB serial console: a line of JSON in, a line of JSON out. {"op":"status"} or any of the dashboard's. ----

void serialLine(const String& line) {
  JsonDocument args;
  if (deserializeJson(args, line) != DeserializationError::Ok) {
    Serial.println("{\"ok\":false,\"message\":\"Send one line of JSON, such as {\\\"op\\\":\\\"status\\\"}.\"}");
    return;
  }
  const String op = args["op"] | "";
  if (op == "status") {
    Serial.println(statusJson());
    return;
  }
  if (op == "wifiscan") {
    Serial.println(wifiScanJson());
    return;
  }
#ifdef BRIDGE_SIMULATE
  // Testing only, never in a released build: {"op":"simulate","n":150} lets go of the pad and puts a made-up walk
  // of n seconds, ending now, in the spool, as if it had been walked while Tread was away. {"op":"release"} takes
  // the pad up again.
  if (op == "simulate") {
    const uint32_t n = args["n"] | 150u;
    pad::holdOff(true);
    delay(1500);
    const uint64_t end = clk::nowMs();
    for (uint32_t i = 0; i < n; i++) {
      Reading r{};
      r.atMs = end - static_cast<uint64_t>(n - i) * 1000ULL;
      r.state = 3;
      r.speedCenti = 300;
      r.elapsedS = i + 1;
      r.distanceM = (i + 1) * 5 / 6;
      r.energyDeci = (i + 1) * 6 / 10;
      r.steps = (i + 1) * 17 / 10;
      r.countdown = kNoCountdown;
      spool::push(r);
    }
    Serial.println("{\"ok\":true,\"message\":\"A made-up walk is in the spool.\"}");
    return;
  }
  if (op == "release") {
    pad::holdOff(false);
    Serial.println("{\"ok\":true,\"message\":\"The pad is taken up again.\"}");
    return;
  }
#endif
  String message;
  const int code = run(op, args.as<JsonVariantConst>(), message);
  Serial.println(String("{\"ok\":") + (code == 200 ? "true" : "false") + ",\"message\":\"" + jsonEscape(message) + "\"}");
}

void pollSerial() {
  static String line;
  while (Serial.available() > 0) {
    const char c = static_cast<char>(Serial.read());
    if (c == '\n' || c == '\r') {
      line.trim();
      if (line.length() > 0) serialLine(line);
      line = "";
    } else if (line.length() < 512) {
      line += c;
    }
  }
}

// ---- Wi-Fi ----

String hostOf(const String& name) {
  String out;
  for (size_t i = 0; i < name.length(); i++) {
    const char c = static_cast<char>(tolower(static_cast<unsigned char>(name[i])));
    if (isalnum(static_cast<unsigned char>(c))) out += c;
    else if (out.length() > 0 && !out.endsWith("-")) out += '-';
  }
  while (out.endsWith("-")) out.remove(out.length() - 1);
  return out.length() > 0 ? out : String("tread-bridge");
}

void join() {
  const Settings s = settings::get();
  wifiSsidInUse = s.wifiSsid;
  wifiPassInUse = s.wifiPass;
  lastStaTryMs = millis();
  staDownSinceMs = millis();
  WiFi.disconnect();
  if (s.wifiSsid.length() == 0) return;
  logbook::add("Wi-Fi: joining %s.", s.wifiSsid.c_str());
  WiFi.begin(s.wifiSsid.c_str(), s.wifiPass.length() > 0 ? s.wifiPass.c_str() : nullptr);
}

void setAp(bool on) {
  if (on == apOn) return;
  apOn = on;
  if (on) {
    WiFi.mode(WIFI_AP_STA);
    WiFi.softAP(apSsid.c_str());
    logbook::add("Wi-Fi: the setup network %s is up (open, http://192.168.4.1).", apSsid.c_str());
  } else {
    WiFi.softAPdisconnect(true);
    WiFi.mode(WIFI_STA);
    logbook::add("Wi-Fi: the setup network is down again.");
  }
}

void tendWifi() {
  const uint32_t now = millis();
  if (wifiSeen != settings::version()) {
    wifiSeen = settings::version();
    const Settings s = settings::get();
    if (s.wifiSsid != wifiSsidInUse || s.wifiPass != wifiPassInUse) join();
    const String wanted = hostOf(s.name);
    if (wanted != host) {
      host = wanted;
      if (mdnsOn) {
        MDNS.end();
        mdnsOn = false;
        staWasConnected = false;
      }
    }
  }

  const bool up = WiFi.status() == WL_CONNECTED;
  if (!up && wifiReason != 0 && wifiReason != wifiReasonTold) {
    wifiReasonTold = wifiReason;
    logbook::add("Wi-Fi: %s (reason %u)", wifiProblem(wifiReason), static_cast<unsigned>(wifiReason));
  }
  if (up && !staWasConnected) {
    wifiReason = wifiReasonTold = 0;
    staUpSinceMs = now;
    logbook::add("Wi-Fi: on %s as %s (http://%s.local).", wifiSsidInUse.c_str(), WiFi.localIP().toString().c_str(), host.c_str());
    configTime(0, 0, "pool.ntp.org", "time.google.com", "time.cloudflare.com");
    if (!mdnsOn && MDNS.begin(host.c_str())) {
      MDNS.addService("http", "tcp", 80);
      mdnsOn = true;
    }
  } else if (!up && staWasConnected) {
    staDownSinceMs = now;
    logbook::add("Wi-Fi: lost %s.", wifiSsidInUse.c_str());
  }
  staWasConnected = up;

  // The setup network: while there is no Wi-Fi to join or it cannot be joined, and when the button asks for it.
  const bool setup = setupUntilMs != 0 && static_cast<int32_t>(now - setupUntilMs) < 0;
  if (!setup) setupUntilMs = 0;
  if (setup || wifiSsidInUse.length() == 0 || (!up && now - staDownSinceMs > kApAfterMs)) setAp(true);
  else if (up && now - staUpSinceMs > kApLingerMs) setAp(false);

  // With the setup network up, joining is tried again only now and then: each try takes the radio off the
  // channel the setup network's visitors are on.
  if (!up && wifiSsidInUse.length() > 0 && now - lastStaTryMs > (apOn ? 30000u : 15000u)) {
    lastStaTryMs = now;
    WiFi.disconnect();
    WiFi.begin(wifiSsidInUse.c_str(), wifiPassInUse.length() > 0 ? wifiPassInUse.c_str() : nullptr);
  }
}

// ---- the light and the button ----

void tendLight() {
  static uint32_t lastMs = 0;
  const uint32_t now = millis();
  if (now - lastMs < 50) return;
  lastMs = now;
  const pad::Status p = pad::status();
  const uplink::Status u = uplink::status();
  const bool wifi = WiFi.status() == WL_CONNECTED;
  const float breath = 0.5f + 0.5f * sinf(now / 600.0f);
  uint8_t r = 0, g = 0, b = 0;
  if (buttonDownMs != 0 && now - buttonDownMs > kButtonHoldMs) {
    r = g = b = 30;                                    // white: the button was held long enough
  } else if (!wifi) {
    b = static_cast<uint8_t>(4 + 26 * breath);         // blue, breathing: no Wi-Fi (the setup network may be up)
  } else if (!p.linked) {
    r = 24;                                            // amber: no treadmill
    g = 12;
  } else if (!u.connected) {
    r = 16;                                            // purple: readings are being kept, Tread is away
    b = 22;
  } else if ((p.latest.state & kStateMask) == 3 && p.hasReading) {
    g = static_cast<uint8_t>(6 + 30 * breath);         // green, breathing: walking
  } else {
    g = 8;                                             // green: all well
  }
  neopixelWrite(kLedPin, r, g, b);
}

void tendButton() {
  const bool down = digitalRead(kButtonPin) == LOW;
  const uint32_t now = millis();
  if (down && buttonDownMs == 0) {
    buttonDownMs = now == 0 ? 1 : now;
    buttonHandled = false;
  } else if (down && !buttonHandled && now - buttonDownMs > kButtonHoldMs) {
    buttonHandled = true;
    setupUntilMs = now + kSetupModeMs;
    if (setupUntilMs == 0) setupUntilMs = 1;
    logbook::add("Button: the setup network is on for ten minutes.");
  } else if (!down) {
    buttonDownMs = 0;
  }
}

}  // namespace

void setup() {
  Serial.begin(115200);
  pinMode(kButtonPin, INPUT_PULLUP);
  neopixelWrite(kLedPin, 0, 0, 20);
  logbook::begin();
  settings::begin();
  logbook::add("Tread Bridge %s, id %s. Started after: %s.", BRIDGE_FIRMWARE, deviceId().c_str(), resetReason());

  const Settings s = settings::get();
  host = hostOf(s.name);
  apSsid = "Tread-Bridge-" + deviceId().substring(8);
  apSsid.toUpperCase();
  apSsid.replace("TREAD-BRIDGE-", "Tread-Bridge-");
  WiFi.persistent(false);
  WiFi.mode(WIFI_STA);
  WiFi.setHostname(host.c_str());
  WiFi.setAutoReconnect(true);
  WiFi.onEvent([](arduino_event_id_t, arduino_event_info_t info) { wifiReason = info.wifi_sta_disconnected.reason; },
      ARDUINO_EVENT_WIFI_STA_DISCONNECTED);
  wifiSeen = settings::version();
  join();

  spool::begin();
  pad::begin();
  uplink::begin();
  startServer();
}

void loop() {
  tendWifi();
  server.handleClient();
  pollSerial();
  tendButton();
  tendLight();
  if (!clockWasSynced && clk::synced()) {
    clockWasSynced = true;
    spool::clockSynced();
    logbook::add("Clock: set.");
  }
  spool::tick(uplink::live());
  if (restartAtMs != 0 && static_cast<int32_t>(millis() - restartAtMs) >= 0) {
    spool::tick(false);
    ESP.restart();
  }
  delay(5);
}
