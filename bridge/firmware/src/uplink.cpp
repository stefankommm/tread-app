#include "uplink.h"

#include <ArduinoJson.h>
#include <WebSocketsClient.h>
#include <WiFi.h>

#include "pad.h"
#include "spool.h"

namespace uplink {

namespace {

constexpr const char* kPath = "/api/bridge/v1/link";
constexpr uint16_t kDefaultPort = 5742;
constexpr size_t kBatch = 24;
// Readings sent and not yet acknowledged, at most; and how long an acknowledgement may take before they go again.
constexpr uint32_t kWindow = 240;
constexpr uint32_t kResendAfterMs = 8000;
constexpr uint32_t kPadEveryMs = 5000;

SemaphoreHandle_t lock = nullptr;
Status shared;
volatile bool liveNow = false;

WebSocketsClient ws;
bool begun = false;
bool connected = false;
bool isOpen = false;
uint32_t settingsSeen = UINT32_MAX;
uint32_t padSeen = UINT32_MAX;
uint32_t lastPadMs = 0;
uint32_t cursor = 0;  // the next reading to send
uint32_t lastAckMs = 0;
uint32_t downSinceMs = 0;
String endpoint;

struct Guard {
  Guard() { xSemaphoreTake(lock, portMAX_DELAY); }
  ~Guard() { xSemaphoreGive(lock); }
};

void setProblem(const String& problem) {
  Guard guard;
  shared.problem = problem;
}

void publish() {
  Guard guard;
  shared.connected = connected;
  shared.open = isOpen;
  shared.lastAckMs = lastAckMs;
}

// "ws://host:port", "http://host:port", "host:port" or "host".
bool parse(const String& url, String& host, uint16_t& port) {
  String rest = url;
  rest.trim();
  const int scheme = rest.indexOf("://");
  if (scheme >= 0) rest = rest.substring(scheme + 3);
  const int slash = rest.indexOf('/');
  if (slash >= 0) rest = rest.substring(0, slash);
  const int colon = rest.lastIndexOf(':');
  port = kDefaultPort;
  if (colon > 0) {
    const long given = rest.substring(colon + 1).toInt();
    if (given <= 0 || given > 65535) return false;
    port = static_cast<uint16_t>(given);
    rest = rest.substring(0, colon);
  }
  host = rest;
  return host.length() > 0;
}

String padJson() {
  const Settings s = settings::get();
  String out = "\"pad\":";
  if (s.padAddr.length() == 0) {
    out += "null";
  } else {
    const pad::Status p = pad::status();
    char numbers[96];
    snprintf(numbers, sizeof numbers, "\"minKmh\":%.2f,\"maxKmh\":%.2f,\"stepKmh\":%.2f", p.info.minKmh, p.info.maxKmh, p.info.stepKmh);
    out += "{\"addr\":\"" + jsonEscape(s.padAddr) + "\",\"name\":\"" + jsonEscape(s.padName) + "\",\"proto\":\"urevo\"";
    out += String(",\"linked\":") + (p.linked ? "true" : "false") + ",\"known\":" + (p.info.known ? "true" : "false");
    out += ",\"model\":\"" + jsonEscape(p.info.model) + "\",\"fw\":\"" + jsonEscape(p.info.firmware) + "\"";
    out += ",\"maker\":\"" + jsonEscape(p.info.manufacturer) + "\",\"serial\":\"" + jsonEscape(p.info.serial) + "\"";
    out += String(",\"units\":\"") + (p.info.imperial ? "mph" : "km/h") + "\"," + numbers;
    out += String(",\"steps\":") + (p.info.countsSteps ? "true" : "false") + ",\"energy\":" + (p.info.reportsEnergy ? "true" : "false") + "}";
  }
  out += ",\"q\":";
  out += spool::pending();
  return out;
}

void sendPad() {
  String message = "{\"t\":\"pad\"," + padJson() + "}";
  ws.sendTXT(message);
  padSeen = pad::version();
  lastPadMs = millis();
}

void onMessage(const uint8_t* payload, size_t length) {
  JsonDocument doc;
  if (deserializeJson(doc, payload, length) != DeserializationError::Ok) return;
  const char* type = doc["t"] | "";
  if (strcmp(type, "ack") == 0) {
    spool::ack(doc["s"] | 0u);
    lastAckMs = millis();
  } else if (strcmp(type, "welcome") == 0) {
    const uint64_t now = doc["now"] | 0ULL;
    // Tread's clock stands in when no time server answers (a network without internet).
    if (!clk::synced() && now > 1700000000000ULL) {
      clk::set(now);
      spool::clockSynced();
      logbook::add("Clock: set from Tread.");
    }
  } else if (strcmp(type, "open") == 0) {
    isOpen = true;
    cursor = spool::acked();
    lastAckMs = millis();
    logbook::add("Tread: recording from this bridge (%u readings waiting).", static_cast<unsigned>(spool::pending()));
  } else if (strcmp(type, "close") == 0) {
    isOpen = false;
    logbook::add("Tread: stopped recording from this bridge.");
  } else if (strcmp(type, "cmd") == 0) {
    const char* op = doc["op"] | "";
    const uint32_t id = doc["id"] | 0u;
    const float kmh = doc["kmh"] | 0.0f;
    if (strcmp(op, "start") == 0) pad::command(id, pad::Op::Start, 0);
    else if (strcmp(op, "pause") == 0) pad::command(id, pad::Op::Pause, 0);
    else if (strcmp(op, "end") == 0) pad::command(id, pad::Op::End, 0);
    else if (strcmp(op, "speed") == 0) pad::command(id, pad::Op::Speed, kmh);
    else {
      String message = "{\"t\":\"res\",\"id\":" + String(id) + ",\"ok\":false,\"err\":\"The bridge does not know this command.\"}";
      ws.sendTXT(message);
    }
  }
  publish();
}

void onEvent(WStype_t type, uint8_t* payload, size_t length) {
  switch (type) {
    case WStype_CONNECTED: {
      connected = true;
      isOpen = false;
      downSinceMs = 0;
      const Settings s = settings::get();
      String hello = "{\"t\":\"hello\",\"v\":1,\"id\":\"" + deviceId() + "\",\"name\":\"" + jsonEscape(s.name) + "\",\"fw\":\"" BRIDGE_FIRMWARE "\"," + padJson() + "}";
      ws.sendTXT(hello);
      padSeen = pad::version();
      lastPadMs = millis();
      {
        Guard guard;
        shared.connectedSinceMs = millis();
        shared.problem = "";
      }
      logbook::add("Tread: connected to %s.", endpoint.c_str());
      publish();
      break;
    }
    case WStype_DISCONNECTED:
      if (connected) logbook::add("Tread: the connection to %s is gone.", endpoint.c_str());
      connected = false;
      isOpen = false;
      if (downSinceMs == 0) downSinceMs = millis();
      publish();
      break;
    case WStype_TEXT:
      onMessage(payload, length);
      break;
    default: break;
  }
}

void configure() {
  const Settings s = settings::get();
  String host;
  uint16_t port = 0;
  if (begun) {
    ws.disconnect();
    connected = false;
    isOpen = false;
    begun = false;
  }
  const bool ok = s.serverUrl.length() > 0 && s.serverToken.length() > 0 && parse(s.serverUrl, host, port);
  {
    Guard guard;
    shared.configured = ok;
    shared.problem = s.serverUrl.length() == 0 ? "" : ok ? "" : "The address of Tread is not one the bridge can read: use ws://host:port.";
  }
  publish();
  if (!ok) return;
  endpoint = host + ":" + String(port);
  static String header;
  header = "Authorization: Bearer " + s.serverToken;
  ws.begin(host, port, kPath);
  ws.setExtraHeaders(header.c_str());
  ws.onEvent(onEvent);
  ws.setReconnectInterval(5000);
  // A link that went quiet (the computer went to sleep) is taken down, so that readings go to flash.
  ws.enableHeartbeat(10000, 4000, 2);
  begun = true;
  downSinceMs = millis();
}

void sendReadings() {
  const uint32_t acked = spool::acked();
  if (cursor < acked) cursor = acked;
  if (cursor > acked && millis() - lastAckMs > kResendAfterMs) {
    // Sent and never acknowledged: they go again.
    cursor = acked;
    lastAckMs = millis();
  }
  if (cursor - acked >= kWindow) return;
  static Reading batch[kBatch];
  uint32_t from = cursor;
  const size_t n = spool::read(from, batch, kBatch);
  if (n == 0) return;
  String message;
  message.reserve(64 + n * 72);
  message = "{\"t\":\"r\",\"s\":";
  message += from;
  message += ",\"d\":[";
  char item[96];
  for (size_t i = 0; i < n; i++) {
    const Reading& r = batch[i];
    snprintf(item, sizeof item, "%s[%llu,%u,%u,%u,%u,%u,%u,%d]", i == 0 ? "" : ",", static_cast<unsigned long long>(r.atMs),
        static_cast<unsigned>(r.state & kStateMask), static_cast<unsigned>(r.speedCenti), static_cast<unsigned>(r.elapsedS),
        static_cast<unsigned>(r.distanceM), static_cast<unsigned>(r.energyDeci), static_cast<unsigned>(r.steps),
        r.countdown == kNoCountdown ? -1 : static_cast<int>(r.countdown));
    message += item;
  }
  message += "]}";
  if (!ws.sendTXT(message)) return;
  if (cursor == acked) lastAckMs = millis();
  cursor = from + n;
  Guard guard;
  shared.sent += n;
}

void task(void*) {
  for (;;) {
    if (settingsSeen != settings::version()) {
      // Only when the address or the token changed: choosing another pad must not drop the link.
      static String url, token;
      const Settings s = settings::get();
      settingsSeen = settings::version();
      if (!begun || s.serverUrl != url || s.serverToken != token) {
        url = s.serverUrl;
        token = s.serverToken;
        configure();
      }
    }
    if (begun && WiFi.status() == WL_CONNECTED) {
      ws.loop();
      if (connected) {
        if (padSeen != pad::version() || millis() - lastPadMs >= kPadEveryMs) sendPad();
        pad::Result result;
        while (pad::takeResult(result)) {
          char numbers[48];
          snprintf(numbers, sizeof numbers, ",\"kmh\":%.2f", result.kmh);
          String message = "{\"t\":\"res\",\"id\":" + String(result.id) + ",\"ok\":" + (result.ok ? "true" : "false") + numbers
              + ",\"err\":\"" + jsonEscape(result.error) + "\"}";
          ws.sendTXT(message);
        }
        if (isOpen) sendReadings();
      } else if (downSinceMs != 0 && millis() - downSinceMs > 15000) {
        setProblem("Tread does not answer at " + endpoint + ". Is it running, is receiving from the network switched on, and is the token the one it shows?");
      }
    } else if (connected) {
      ws.disconnect();
      connected = false;
      isOpen = false;
      publish();
    }
    // Results of commands sent before the link dropped have nobody to go to.
    if (!connected) {
      pad::Result stale;
      while (pad::takeResult(stale)) {}
    }
    liveNow = connected && isOpen && spool::pending() < 60 && (spool::pending() == 0 || millis() - lastAckMs < kResendAfterMs);
    vTaskDelay(pdMS_TO_TICKS(connected ? 15 : 100));
  }
}

}  // namespace

void begin() {
  lock = xSemaphoreCreateMutex();
  xTaskCreatePinnedToCore(task, "uplink", 8192, nullptr, 1, nullptr, 1);
}

Status status() {
  Guard guard;
  return shared;
}

bool live() { return liveNow; }

}  // namespace uplink
