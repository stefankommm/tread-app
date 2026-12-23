#include "common.h"

#include <Preferences.h>
#include <WiFi.h>
#include <stdarg.h>
#include <sys/time.h>

namespace {

SemaphoreHandle_t settingsLock = nullptr;
Settings current;
uint32_t settingsVersion = 0;

SemaphoreHandle_t logLock = nullptr;
constexpr int kLogLines = 40;
struct Line {
  uint32_t at;
  char text[200];
};
Line lines[kLogLines];
int lineCount = 0, lineNext = 0;

}  // namespace

namespace settings {

void begin() {
  settingsLock = xSemaphoreCreateMutex();
  Preferences p;
  p.begin("bridge", true);
  current.name = p.getString("name", "Tread Bridge");
  current.wifiSsid = p.getString("ssid", "");
  current.wifiPass = p.getString("pass", "");
  current.serverUrl = p.getString("url", "");
  current.serverToken = p.getString("token", "");
  current.padAddr = p.getString("pad", "");
  current.padAddrType = p.getUChar("padType", 0);
  current.padName = p.getString("padName", "");
  current.password = p.getString("pw", "");
  p.end();
}

Settings get() {
  xSemaphoreTake(settingsLock, portMAX_DELAY);
  Settings copy = current;
  xSemaphoreGive(settingsLock);
  return copy;
}

void put(const Settings& next) {
  xSemaphoreTake(settingsLock, portMAX_DELAY);
  Preferences p;
  p.begin("bridge", false);
  // Only what changed is written: flash wears.
  if (next.name != current.name) p.putString("name", next.name);
  if (next.wifiSsid != current.wifiSsid) p.putString("ssid", next.wifiSsid);
  if (next.wifiPass != current.wifiPass) p.putString("pass", next.wifiPass);
  if (next.serverUrl != current.serverUrl) p.putString("url", next.serverUrl);
  if (next.serverToken != current.serverToken) p.putString("token", next.serverToken);
  if (next.padAddr != current.padAddr) p.putString("pad", next.padAddr);
  if (next.padAddrType != current.padAddrType) p.putUChar("padType", next.padAddrType);
  if (next.padName != current.padName) p.putString("padName", next.padName);
  if (next.password != current.password) p.putString("pw", next.password);
  p.end();
  current = next;
  settingsVersion++;
  xSemaphoreGive(settingsLock);
}

uint32_t version() { return settingsVersion; }

}  // namespace settings

namespace clk {

// Any time before this is the ESP32 counting from 1970 at boot.
constexpr time_t kEarliest = 1700000000;

bool synced() { return time(nullptr) > kEarliest; }

uint64_t nowMs() {
  struct timeval tv;
  gettimeofday(&tv, nullptr);
  return static_cast<uint64_t>(tv.tv_sec) * 1000ULL + tv.tv_usec / 1000;
}

void set(uint64_t unixMs) {
  struct timeval tv;
  tv.tv_sec = static_cast<time_t>(unixMs / 1000);
  tv.tv_usec = static_cast<suseconds_t>((unixMs % 1000) * 1000);
  settimeofday(&tv, nullptr);
}

int64_t uptimeOffsetMs() { return static_cast<int64_t>(nowMs()) - static_cast<int64_t>(millis()); }

}  // namespace clk

namespace logbook {

void begin() { logLock = xSemaphoreCreateMutex(); }

void add(const char* format, ...) {
  char text[sizeof(Line::text)];
  va_list args;
  va_start(args, format);
  vsnprintf(text, sizeof text, format, args);
  va_end(args);
  Serial.printf("[%lu] %s\n", static_cast<unsigned long>(millis() / 1000), text);
  if (logLock == nullptr) return;
  xSemaphoreTake(logLock, portMAX_DELAY);
  lines[lineNext].at = millis() / 1000;
  strlcpy(lines[lineNext].text, text, sizeof(Line::text));
  lineNext = (lineNext + 1) % kLogLines;
  if (lineCount < kLogLines) lineCount++;
  xSemaphoreGive(logLock);
}

String json() {
  String out = "[";
  xSemaphoreTake(logLock, portMAX_DELAY);
  for (int i = 0; i < lineCount; i++) {
    const Line& line = lines[(lineNext - lineCount + i + kLogLines) % kLogLines];
    if (i > 0) out += ',';
    out += "{\"t\":";
    out += line.at;
    out += ",\"m\":\"";
    out += jsonEscape(line.text);
    out += "\"}";
  }
  xSemaphoreGive(logLock);
  out += "]";
  return out;
}

}  // namespace logbook

String deviceId() {
  uint8_t mac[6];
  WiFi.macAddress(mac);
  char text[13];
  snprintf(text, sizeof text, "%02x%02x%02x%02x%02x%02x", mac[0], mac[1], mac[2], mac[3], mac[4], mac[5]);
  return text;
}

String jsonEscape(const String& text) {
  String out;
  out.reserve(text.length() + 8);
  for (size_t i = 0; i < text.length(); i++) {
    const char c = text[i];
    if (c == '"' || c == '\\') {
      out += '\\';
      out += c;
    } else if (static_cast<unsigned char>(c) < 0x20) {
      char u[8];
      snprintf(u, sizeof u, "\\u%04x", c);
      out += u;
    } else {
      out += c;
    }
  }
  return out;
}
