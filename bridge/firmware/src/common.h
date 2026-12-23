// What every part of the bridge shares: the reading record, the settings, the clock and the log.
#pragma once
#include <Arduino.h>

#define BRIDGE_FIRMWARE "0.1.0"

// One reading of the pad, as it is kept in the spool and sent to Tread. 28 bytes, written to flash as it is.
struct __attribute__((packed)) Reading {
  uint64_t atMs;        // Unix time in ms when the notification arrived (uptime ms while kUnsynced is set)
  uint32_t elapsedS;    // belt time of the pad's session
  uint32_t distanceM;   // metres in the pad's session
  uint32_t energyDeci;  // tenths of a kcal in the pad's session
  uint32_t steps;       // steps in the pad's session
  uint16_t speedCenti;  // hundredths of a km/h
  uint8_t state;        // urevo::Belt, plus kUnsynced
  uint8_t countdown;    // seconds until the belt moves while starting; 0xFF when none
};
static_assert(sizeof(Reading) == 28, "the spool's files hold 28-byte records");

constexpr uint8_t kUnsynced = 0x80;    // the clock was not set yet: atMs is uptime, fixed once it is
constexpr uint8_t kStateMask = 0x0F;
constexpr uint8_t kNoCountdown = 0xFF;

// ---- settings (NVS) ----
struct Settings {
  String name;         // what the bridge calls itself, and its mDNS name
  String wifiSsid, wifiPass;
  String serverUrl;    // ws://host:port (Tread's network port); the path is the bridge's own
  String serverToken;  // Tread's ingest token
  String padAddr;      // the chosen pad's Bluetooth address, "" when none
  uint8_t padAddrType = 0;
  String padName;
  String password;     // the dashboard's, "" for none
};

namespace settings {
void begin();
Settings get();            // a copy, safe from any task
void put(const Settings&); // saves and replaces
uint32_t version();        // goes up at every put
}  // namespace settings

// ---- clock ----
namespace clk {
bool synced();
uint64_t nowMs();              // Unix ms; only meaningful when synced()
void set(uint64_t unixMs);     // from Tread's welcome, when NTP has not answered
int64_t uptimeOffsetMs();      // nowMs() - millis(), for fixing readings taken before the clock was set
}  // namespace clk

// ---- log: the last lines, for the dashboard; also printed on the USB serial port ----
namespace logbook {
void begin();
void add(const char* format, ...) __attribute__((format(printf, 1, 2)));
String json();  // a JSON array of {"t": uptime seconds, "m": text}
}  // namespace logbook

String deviceId();  // the ESP32's own address, twelve hex digits
String jsonEscape(const String& text);
