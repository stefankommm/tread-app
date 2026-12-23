// The Bluetooth side: finds walking pads, keeps the link to the chosen one, turns its notifications into readings
// (into the spool) and Tread's commands into writes. Runs in its own task.
#pragma once
#include <vector>

#include "common.h"

namespace pad {

struct Found {
  String addr;
  uint8_t addrType;
  String name;
  int rssi;
  // "urevo": a Urevo pad by its name or maker bytes. "ftms": some other fitness machine, which this firmware
  // cannot talk to yet. "": anything else with a name.
  String kind;
  uint32_t seenMs;
};

// What the linked pad said about itself in the handshake.
struct Info {
  bool known = false;  // a handshake has completed since the pad was chosen
  String model, firmware, manufacturer, serial;
  bool imperial = false;
  float minKmh = 1.0f, maxKmh = 6.0f, stepKmh = 0.1f;
  bool countsSteps = true;
  bool reportsEnergy = true;
  bool hasConfig = false;
  uint8_t configFlags = 0;
};

struct Status {
  bool linked = false;
  String problem;       // why the last attempt failed; "" when nothing is wrong
  int rssi = 0;
  uint32_t linkedSinceMs = 0;
  bool hasReading = false;
  Reading latest{};
  uint32_t latestAtMs = 0;  // millis() of the latest reading
  Info info;
  bool scanning = false;
};

enum class Op : uint8_t { Start, Pause, End, Speed };

struct Result {
  uint32_t id;
  bool ok;
  float kmh;       // the speed asked of the pad, for Speed
  char error[160];
};

void begin();

Status status();
// Goes up whenever linked, the handshake's info or the chosen pad changes.
uint32_t version();

// Scans for about six seconds; what it finds shows in found().
void startScan();
std::vector<Found> found();

// A belt command from Tread; its result comes out of takeResult() when the pad has answered (or not).
void command(uint32_t id, Op op, float kmh);
bool takeResult(Result& out);

// For builds with BRIDGE_SIMULATE only: lets go of the pad and leaves it alone, so that made-up readings can stand
// in for it.
void holdOff(bool on);

}  // namespace pad
