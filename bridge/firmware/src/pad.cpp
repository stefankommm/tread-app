#include "pad.h"

#include <NimBLEDevice.h>
#include <Preferences.h>
#include <algorithm>
#include <cmath>
#include <functional>

#include "spool.h"
#include "uplink.h"
#include "urevo.h"

namespace pad {

namespace {

using urevo::Belt;

// As the app's driver: ask for the stream again after 5 s of silence, give up after 15 s.
constexpr uint32_t kRearmAfterMs = 5000;
constexpr uint32_t kGiveUpAfterMs = 15000;
constexpr uint32_t kAckTimeoutMs = 2000;
constexpr uint32_t kStopTimeoutMs = 10000;
constexpr uint32_t kHandshakeAnswersMs = 1500;
constexpr uint32_t kConnectTimeoutMs = 6000;
constexpr uint32_t kScanMs = 6000;
// While Tread is not taking readings as they come, one that says nothing new is kept only this often.
constexpr uint32_t kQuietKeepMs = 10000;
constexpr uint32_t kIdleKeepMs = 300000;
constexpr double kKmPerMile = 1.609344;

const char* const kNotLinked = "The treadmill is not connected to the bridge.";
const char* const kNotTaken = "The treadmill did not take the command. If it is in standby, wake it with its remote and try again.";
const char* const kWriteStuck = "The treadmill did not take the command: Bluetooth did not finish sending it.";

struct RawFrame {
  uint32_t atUptimeMs;
  uint64_t atMs;
  bool synced;
  uint8_t length;
  uint8_t bytes[24];
};

struct Command {
  uint32_t id;
  Op op;
  float kmh;
};

SemaphoreHandle_t lock = nullptr;
QueueHandle_t frames = nullptr;
QueueHandle_t commands = nullptr;
QueueHandle_t results = nullptr;

// ---- shared, under lock ----
Status shared;
std::vector<Found> foundList;
volatile uint32_t sharedVersion = 0;
volatile bool scanRequested = false;

// ---- the pad task's own ----
NimBLEClient* client = nullptr;
NimBLERemoteCharacteristic* commandChar = nullptr;
volatile bool linkLost = false;
bool linked = false;
volatile bool held_off = false;  // simulation builds: the pad is left alone
String chosenAddr;
uint8_t chosenType = 0;
uint32_t settingsSeen = UINT32_MAX;
uint32_t nextAttemptMs = 0;
uint32_t lastHeardMs = 0, lastRearmMs = 0, lastRssiMs = 0;

bool rulesKnown = false;
urevo::Rules rules = urevo::kUrtm028;
urevo::Learner learner;
urevo::Unwrap unwrap;
bool energyFromStatus = true;
bool countsSteps = true;
double kmPerUnit = 1.0;
int minTenths = 10, maxTenths = 60, stepTenths = 1;

bool haveLimits = false, haveConfig = false;
urevo::Frame limitsFrame, configFrame;
bool holding = false;  // the handshake: status frames wait until the units are known
std::vector<RawFrame> held;

bool hasLatest = false;
Reading latest{};
bool hasKept = false;
Reading kept{};  // the last reading put in the spool
uint32_t keptAtMs = 0;

uint8_t awaitedAck = 0;
bool ackSeen = false;

struct Guard {
  Guard() { xSemaphoreTake(lock, portMAX_DELAY); }
  ~Guard() { xSemaphoreGive(lock); }
};

Belt beltOf(const Reading& reading) { return static_cast<Belt>(reading.state & kStateMask); }

void setProblem(const String& problem) {
  Guard guard;
  if (shared.problem == problem) return;
  shared.problem = problem;
  if (problem.length() > 0) logbook::add("Pad: %s", problem.c_str());
}

void bump() { sharedVersion++; }

// ---- what the pad said about itself, kept across restarts: Tread is told of the treadmill also when the bridge
// comes up with readings of it waiting and the treadmill switched off ----

void saveInfo(const String& addr, const Info& info) {
  Preferences p;
  p.begin("padinfo", false);
  const bool same = p.getString("addr", "") == addr && p.getString("model", "") == info.model && p.getString("fw", "") == info.firmware
      && p.getString("maker", "") == info.manufacturer && p.getString("serial", "") == info.serial && p.getBool("imp", false) == info.imperial
      && p.getFloat("min", 0) == info.minKmh && p.getFloat("max", 0) == info.maxKmh && p.getFloat("step", 0) == info.stepKmh
      && p.getBool("steps", true) == info.countsSteps && p.getBool("energy", true) == info.reportsEnergy;
  if (!same) {
    p.putString("addr", addr);
    p.putString("model", info.model);
    p.putString("fw", info.firmware);
    p.putString("maker", info.manufacturer);
    p.putString("serial", info.serial);
    p.putBool("imp", info.imperial);
    p.putFloat("min", info.minKmh);
    p.putFloat("max", info.maxKmh);
    p.putFloat("step", info.stepKmh);
    p.putBool("steps", info.countsSteps);
    p.putBool("energy", info.reportsEnergy);
  }
  p.end();
}

Info loadInfo(const String& addr) {
  Info info;
  Preferences p;
  p.begin("padinfo", true);
  if (addr.length() > 0 && p.getString("addr", "") == addr) {
    info.known = true;
    info.model = p.getString("model", "");
    info.firmware = p.getString("fw", "");
    info.manufacturer = p.getString("maker", "");
    info.serial = p.getString("serial", "");
    info.imperial = p.getBool("imp", false);
    info.minKmh = p.getFloat("min", 1.0f);
    info.maxKmh = p.getFloat("max", 6.0f);
    info.stepKmh = p.getFloat("step", 0.1f);
    info.countsSteps = p.getBool("steps", true);
    info.reportsEnergy = p.getBool("energy", true);
  }
  p.end();
  return info;
}

// ---- readings ----

bool saysSomethingNew(const Reading& a, const Reading& b) {
  return a.state != b.state || a.elapsedS != b.elapsedS || a.distanceM != b.distanceM || a.energyDeci != b.energyDeci
      || a.steps != b.steps || a.speedCenti != b.speedCenti || a.countdown != b.countdown;
}

void publish(Reading reading, const RawFrame& raw) {
  reading.atMs = raw.synced ? raw.atMs : raw.atUptimeMs;
  if (!raw.synced) reading.state |= kUnsynced;
  latest = reading;
  hasLatest = true;
  {
    Guard guard;
    shared.hasReading = true;
    shared.latest = reading;
    shared.latestAtMs = raw.atUptimeMs;
  }
  // Tread wants every reading while it is listening (it judges the link by their age). While it is not, the ones
  // that repeat the last are thinned out: an idle pad says the same thing every second for days.
  const Belt belt = beltOf(reading);
  const uint32_t every = (belt == Belt::Idle || belt == Belt::Unknown) ? kIdleKeepMs : kQuietKeepMs;
  if (uplink::live() || !hasKept || saysSomethingNew(reading, kept) || raw.atUptimeMs - keptAtMs >= every) {
    spool::push(reading);
    kept = reading;
    hasKept = true;
    keptAtMs = raw.atUptimeMs;
  }
}

void onStatus(const urevo::Frame& frame, const RawFrame& raw) {
  Reading reading{};
  reading.countdown = kNoCountdown;
  reading.state = static_cast<uint8_t>(frame.state);
  if (frame.state == Belt::Idle) {
    // Also the end-of-session summary: its counters belong to a session that is over.
    unwrap.reset();
  } else if (frame.hasReadout) {
    uint32_t duration, energy, steps;
    unwrap.apply(frame, duration, energy, steps);
    reading.speedCenti = static_cast<uint16_t>(lround(frame.speedTenths * 10.0 * kmPerUnit));
    reading.elapsedS = duration;
    reading.distanceM = static_cast<uint32_t>(lround(frame.distanceHundredths * 10.0 * kmPerUnit));
    reading.energyDeci = energyFromStatus ? energy : 0;
    reading.steps = countsSteps ? steps : 0;
  } else {
    // A countdown frame has no counters: those of its session are still the last ones seen. Zeros would look like
    // a new session to Tread.
    if (hasLatest && beltOf(latest) != Belt::Idle && beltOf(latest) != Belt::Unknown) {
      reading.elapsedS = latest.elapsedS;
      reading.distanceM = latest.distanceM;
      reading.energyDeci = latest.energyDeci;
      reading.steps = latest.steps;
    }
    if (frame.hasCountdown) reading.countdown = frame.countdown;
  }
  publish(reading, raw);
}

// For a few seconds after a belt command, what the pad sent goes to the log as it came: the only record of how
// this pad answers, as the app's driver keeps in its own log.
uint32_t traceUntilMs = 0;
int traceLeft = 0;
uint8_t traceLast[4] = {0, 0, 0, 0};

String hexOf(const uint8_t* bytes, size_t length) {
  String text;
  char two[3];
  for (size_t i = 0; i < length; i++) {
    snprintf(two, sizeof two, "%02X", bytes[i]);
    text += two;
  }
  return text;
}

void trace(const RawFrame& raw) {
  if (traceLeft <= 0 || static_cast<int32_t>(millis() - traceUntilMs) > 0 || raw.length < 4) return;
  const bool isStatus = raw.bytes[1] == urevo::kStatusType;
  // Status frames come several a second: only the first, and each whose state changed.
  if (isStatus && memcmp(traceLast, raw.bytes, 3) == 0) return;
  if (isStatus) memcpy(traceLast, raw.bytes, 3);
  traceLeft--;
  logbook::add("Pad: said %s", hexOf(raw.bytes, raw.length).c_str());
}

void handle(const RawFrame& raw) {
  lastHeardMs = raw.atUptimeMs;
  lastRearmMs = 0;
  trace(raw);
  if (!urevo::isFramed(raw.bytes, raw.length)) return;
  const bool isStatus = raw.bytes[1] == urevo::kStatusType;
  urevo::Coverage coverage = urevo::Coverage::FromType;
  if (isStatus) {
    if (rulesKnown) coverage = urevo::coverageFor(rules, raw.bytes, raw.length);
    else if (!learner.learn(raw.bytes, raw.length, coverage)) return;
  }
  if (!urevo::hasValidChecksum(raw.bytes, raw.length, coverage)) return;
  const urevo::Frame frame = urevo::decode(raw.bytes, raw.length);
  switch (frame.kind) {
    case urevo::FrameKind::Status:
      if (holding) {
        if (held.size() < 16) held.push_back(raw);
      } else {
        onStatus(frame, raw);
      }
      break;
    case urevo::FrameKind::Limits:
      limitsFrame = frame;
      haveLimits = true;
      break;
    case urevo::FrameKind::Config:
      configFrame = frame;
      haveConfig = true;
      break;
    case urevo::FrameKind::Ack:
      if (awaitedAck != 0 && frame.command == awaitedAck) ackSeen = true;
      break;
    default: break;
  }
}

// Takes the pad's frames for up to maxMs, until done() says so. False when the time ran out or the link dropped.
bool pump(uint32_t maxMs, const std::function<bool()>& done) {
  const uint32_t start = millis();
  for (;;) {
    if (done()) return true;
    if (linkLost) return false;
    const uint32_t spent = millis() - start;
    if (spent >= maxMs) return false;
    RawFrame raw;
    if (xQueueReceive(frames, &raw, pdMS_TO_TICKS(std::min<uint32_t>(50, maxMs - spent))) == pdTRUE) handle(raw);
  }
}

void onNotify(NimBLERemoteCharacteristic*, uint8_t* data, size_t length, bool) {
  RawFrame raw{};
  raw.atUptimeMs = millis();
  raw.synced = clk::synced();
  raw.atMs = raw.synced ? clk::nowMs() : 0;
  raw.length = static_cast<uint8_t>(std::min(length, sizeof raw.bytes));
  memcpy(raw.bytes, data, raw.length);
  xQueueSend(frames, &raw, 0);
}

class ClientCallbacks : public NimBLEClientCallbacks {
  void onDisconnect(NimBLEClient*, int reason) override {
    linkLost = true;
    (void)reason;
  }
} clientCallbacks;

// ---- link ----

bool write(const uint8_t* frame, size_t length) {
  return commandChar != nullptr && commandChar->writeValue(frame, length, true);
}

String readText(NimBLERemoteService* service, uint16_t uuid) {
  if (service == nullptr) return "";
  NimBLERemoteCharacteristic* c = service->getCharacteristic(NimBLEUUID(uuid));
  if (c == nullptr || !c->canRead()) return "";
  const std::string value = c->readValue();
  String text;
  for (char ch : value) {
    if (ch == 0) break;
    if (static_cast<unsigned char>(ch) >= 0x20 && static_cast<unsigned char>(ch) < 0x7F) text += ch;
  }
  text.trim();
  return text;
}

void drop(const char* why) {
  if (client != nullptr && client->isConnected()) client->disconnect();
  commandChar = nullptr;
  const bool was = linked;
  linked = false;
  linkLost = false;
  hasLatest = false;
  hasKept = false;
  {
    Guard guard;
    shared.linked = false;
    shared.hasReading = false;
  }
  if (was) logbook::add("Pad: the link is gone (%s).", why);
  bump();
}

// Sets the pad up over the connected link, as the app's Urevo driver does. Empty when it worked, else why not.
String handshake(const String& name) {
  NimBLERemoteService* service = client->getService(NimBLEUUID(static_cast<uint16_t>(0xFFF0)));
  NimBLERemoteCharacteristic* statusChar = service ? service->getCharacteristic(NimBLEUUID(static_cast<uint16_t>(0xFFF1))) : nullptr;
  commandChar = service ? service->getCharacteristic(NimBLEUUID(static_cast<uint16_t>(0xFFF2))) : nullptr;
  if (statusChar == nullptr || commandChar == nullptr) {
    return "This device does not have the Urevo walking pad service (FFF1 and FFF2). Only Urevo pads are supported by this firmware.";
  }

  Info info;
  NimBLERemoteService* dis = client->getService(NimBLEUUID(static_cast<uint16_t>(0x180A)));
  info.model = readText(dis, 0x2A24);
  info.serial = readText(dis, 0x2A25);
  info.firmware = readText(dis, 0x2A26);
  info.manufacturer = readText(dis, 0x2A29);

  // FTMS Supported Speed Range: three uint16 in 0.01 km/h, the one place the pad states its speeds in a fixed unit.
  double ftmsMin = 1.0, ftmsMax = 6.0, ftmsStep = 0.1;
  if (NimBLERemoteService* ftms = client->getService(NimBLEUUID(static_cast<uint16_t>(0x1826)))) {
    NimBLERemoteCharacteristic* range = ftms->getCharacteristic(NimBLEUUID(static_cast<uint16_t>(0x2AD4)));
    if (range != nullptr && range->canRead()) {
      const std::string v = range->readValue();
      if (v.size() >= 6) {
        const auto u16 = [&](size_t i) { return static_cast<uint8_t>(v[i]) | (static_cast<uint8_t>(v[i + 1]) << 8); };
        const double lo = u16(0) / 100.0, hi = u16(2) / 100.0, st = u16(4) / 100.0;
        if (hi > lo && st > 0) {
          ftmsMin = lo;
          ftmsMax = hi;
          ftmsStep = st;
        }
      }
    }
  }

  rulesKnown = urevo::rulesForModel(name.c_str(), rules) || urevo::rulesForModel(info.model.c_str(), rules);
  learner = urevo::Learner();
  if (!rulesKnown) logbook::add("Pad: %s is not a model the bridge knows; it learns the checksum from the status frames.", name.c_str());
  // The URTM028 counts energy in its status frames; on its siblings those bytes are not known to be energy.
  energyFromStatus = !rulesKnown || (rules.fullStatus == urevo::kUrtm028.fullStatus && rules.shortStatus == urevo::kUrtm028.shortStatus);
  unwrap.reset();

  xQueueReset(frames);
  haveLimits = haveConfig = false;
  holding = true;
  held.clear();
  if (!statusChar->subscribe(true, onNotify, true)) {
    holding = false;
    return "The treadmill did not confirm the subscription.";
  }
  uint8_t frame[urevo::kMaxCommandLength];
  if (!write(frame, urevo::buildSubscribe(frame)) || !write(frame, urevo::buildQueryLimits(frame)) || !write(frame, urevo::buildQueryConfig(frame))) {
    holding = false;
    return "The treadmill did not take the handshake.";
  }
  pump(kHandshakeAnswersMs, [] { return haveLimits && haveConfig; });
  if (linkLost) {
    holding = false;
    return "The treadmill disconnected while connecting.";
  }

  bool imperial = false;
  if (haveLimits && limitsFrame.minTenths > 0 && limitsFrame.maxTenths > limitsFrame.minTenths) {
    // Whichever reading of the pad's own top speed, km/h or mph, is closer to what FTMS says in km/h.
    const double asKmh = limitsFrame.maxTenths / 10.0;
    imperial = fabs(asKmh * kKmPerMile - ftmsMax) < fabs(asKmh - ftmsMax);
    minTenths = limitsFrame.minTenths;
    maxTenths = limitsFrame.maxTenths;
    stepTenths = imperial ? 1 : std::max(1, static_cast<int>(lround(ftmsStep * 10)));
  } else {
    logbook::add("Pad: no answer to the limits query; taking its units as metric.");
    minTenths = static_cast<int>(lround(ftmsMin * 10));
    maxTenths = static_cast<int>(lround(ftmsMax * 10));
    stepTenths = std::max(1, static_cast<int>(lround(ftmsStep * 10)));
  }
  kmPerUnit = imperial ? kKmPerMile : 1.0;
  countsSteps = haveConfig ? (configFrame.flags & 0x20) == 0 : true;

  info.known = true;
  info.imperial = imperial;
  info.minKmh = static_cast<float>(round(minTenths * 10.0 * kmPerUnit) / 100.0);
  info.maxKmh = static_cast<float>(round(maxTenths * 10.0 * kmPerUnit) / 100.0);
  info.stepKmh = static_cast<float>(round(stepTenths * 10.0 * kmPerUnit) / 100.0);
  info.countsSteps = countsSteps;
  info.reportsEnergy = energyFromStatus;
  info.hasConfig = haveConfig;
  info.configFlags = haveConfig ? configFrame.flags : 0;
  {
    Guard guard;
    shared.info = info;
  }
  saveInfo(chosenAddr, info);

  // The status frames that came during the handshake, now that the units are known.
  holding = false;
  for (const RawFrame& raw : held) handle(raw);
  held.clear();
  return "";
}

void tryLink() {
  if (client == nullptr) {
    client = NimBLEDevice::createClient();
    client->setClientCallbacks(&clientCallbacks, false);
    client->setConnectTimeout(kConnectTimeoutMs);
  }
  const Settings s = settings::get();
  linkLost = false;
  if (client->isConnected()) client->disconnect();
  // Without the MTU exchange: the URTM028 refuses it, which NimBLE takes for a failed connect while the link stays
  // up. The pad's frames are 19 bytes at most and fit the default.
  if (!client->connect(NimBLEAddress(std::string(chosenAddr.c_str()), chosenType), true, false, false)) {
    setProblem("The treadmill was not found. Is it switched on, and is no other app (Tread on the Mac, the phone's app) connected to it?");
    nextAttemptMs = millis() + 4000;
    return;
  }
  const String problem = handshake(s.padName);
  if (problem.length() > 0) {
    setProblem(problem);
    drop("the handshake failed");
    nextAttemptMs = millis() + 10000;
    return;
  }
  linked = true;
  lastHeardMs = millis();
  lastRearmMs = 0;
  {
    Guard guard;
    shared.linked = true;
    shared.problem = "";
    shared.linkedSinceMs = millis();
    shared.rssi = client->getRssi();
  }
  logbook::add("Pad: linked to %s (%s).", s.padName.c_str(), chosenAddr.c_str());
  bump();
}

// ---- commands ----

// Writes one belt command and waits for its ack. Empty when the pad took it, else why not.
String send(const uint8_t* frame, size_t length) {
  awaitedAck = frame[2];
  ackSeen = false;
  traceUntilMs = millis() + 6000;
  traceLeft = 8;
  memset(traceLast, 0, sizeof traceLast);
  logbook::add("Pad: sent %s", hexOf(frame, length).c_str());
  // Armed before writing: the ack can arrive before the write's own confirmation does.
  if (!write(frame, length)) {
    awaitedAck = 0;
    return kWriteStuck;
  }
  const bool taken = pump(kAckTimeoutMs, [] { return ackSeen; });
  awaitedAck = 0;
  return taken ? "" : kNotTaken;
}

int toTenths(double kmh) {
  const double steps = round((kmh / kmPerUnit * 10 - minTenths) / stepTenths);
  return static_cast<int>(std::min<double>(maxTenths, std::max<double>(minTenths, minTenths + steps * stepTenths)));
}

void run(const Command& command) {
  Result result{};
  result.id = command.id;
  String error;
  uint8_t frame[urevo::kMaxCommandLength];
  const Belt belt = hasLatest ? beltOf(latest) : Belt::Unknown;
  if (!linked) {
    error = kNotLinked;
  } else {
    switch (command.op) {
      case Op::Start:
        // From idle the pad opens a session on 53 01. From paused it does not act on that: 53 09 goes on with it.
        if (belt != Belt::Paused) {
          error = send(frame, urevo::buildStart(frame));
        } else {
          error = send(frame, urevo::buildResume(frame));
          if (error.length() > 0 && !linkLost) error = send(frame, urevo::buildStart(frame));
        }
        break;
      case Op::Pause:
        error = send(frame, urevo::buildPause(frame));
        break;
      case Op::End:
        if (belt == Belt::Idle) break;
        // The pad only ends a session whose belt is still.
        if (belt == Belt::Starting || belt == Belt::Running || belt == Belt::Stopping) {
          if (belt != Belt::Stopping) error = send(frame, urevo::buildPause(frame));
          if (error.length() == 0 && !pump(kStopTimeoutMs, [] { return hasLatest && beltOf(latest) == Belt::Paused; }))
            error = "The belt did not stop, so the session was not ended.";
        }
        if (error.length() == 0) error = send(frame, urevo::buildEnd(frame));
        break;
      case Op::Speed:
        // Only to a belt counting down or running: the pad does nothing with a speed while no session is open, and
        // whether it resumes a paused belt is not known.
        if (belt != Belt::Starting && belt != Belt::Running) {
          error = "Start the treadmill first: a speed is set only while the belt runs.";
        } else if (!std::isfinite(command.kmh) || command.kmh <= 0) {
          error = "The speed must be a number of km/h above 0.";
        } else {
          const int tenths = toTenths(command.kmh);
          error = send(frame, urevo::buildSetSpeed(frame, static_cast<uint16_t>(tenths)));
          result.kmh = static_cast<float>(round(tenths * 10.0 * kmPerUnit) / 100.0);
        }
        break;
    }
  }
  result.ok = error.length() == 0;
  strlcpy(result.error, error.c_str(), sizeof result.error);
  static const char* const names[] = {"start", "pause", "end", "speed"};
  logbook::add("Pad: %s from Tread: %s", names[static_cast<int>(command.op)], result.ok ? "taken." : error.c_str());
  xQueueSend(results, &result, 0);
}

// ---- scanning ----

class ScanCallbacks : public NimBLEScanCallbacks {
  void onResult(const NimBLEAdvertisedDevice* device) override {
    const std::string name = device->haveName() ? device->getName() : "";
    const std::string maker = device->getManufacturerDataCount() > 0 ? device->getManufacturerData(0) : "";
    String lower = name.c_str();
    lower.toLowerCase();
    String kind;
    // As the app's driver: the name, or Urevo's company bytes, which are also the start of the pad's address.
    if (lower.startsWith("urtm") || lower.indexOf("urevo") >= 0 || (maker.size() >= 2 && maker[0] == 0x54 && maker[1] == 0x50)) kind = "urevo";
    else if (device->isAdvertisingService(NimBLEUUID(static_cast<uint16_t>(0x1826)))) kind = "ftms";
    if (kind.length() == 0 && name.empty()) return;

    Found entry{String(device->getAddress().toString().c_str()), device->getAddress().getType(), String(name.c_str()), device->getRSSI(), kind, millis()};
    Guard guard;
    for (Found& known : foundList) {
      if (known.addr != entry.addr) continue;
      if (entry.name.length() == 0) entry.name = known.name;
      if (entry.kind.length() == 0) entry.kind = known.kind;
      known = entry;
      return;
    }
    if (foundList.size() < 32) foundList.push_back(entry);
  }

  void onScanEnd(const NimBLEScanResults&, int) override {
    Guard guard;
    shared.scanning = false;
  }
} scanCallbacks;

void scanNow() {
  {
    Guard guard;
    foundList.clear();
    shared.scanning = true;
  }
  NimBLEScan* scan = NimBLEDevice::getScan();
  scan->setScanCallbacks(&scanCallbacks, false);
  scan->setActiveScan(true);
  scan->setInterval(100);
  scan->setWindow(60);
  scan->clearResults();
  if (!scan->start(kScanMs, false, true)) {
    Guard guard;
    shared.scanning = false;
    logbook::add("Pad: the scan could not be started.");
  }
}

bool scanning() {
  Guard guard;
  return shared.scanning;
}

// ---- the task ----

void task(void*) {
  NimBLEDevice::init("");
  NimBLEDevice::setPower(9);
  for (;;) {
    if (settingsSeen != settings::version()) {
      settingsSeen = settings::version();
      const Settings s = settings::get();
      if (s.padAddr != chosenAddr || s.padAddrType != chosenType) {
        drop("another treadmill was chosen");
        chosenAddr = s.padAddr;
        chosenType = s.padAddrType;
        nextAttemptMs = 0;
        const Info remembered = loadInfo(chosenAddr);
        {
          Guard guard;
          shared.info = remembered;
          shared.problem = "";
        }
        bump();
      }
    }

    if (scanRequested && !scanning()) {
      scanRequested = false;
      scanNow();
    }

    if (linked && linkLost) {
      drop("the treadmill disconnected");
      nextAttemptMs = millis() + 2000;
    }
    if (held_off) {
      if (linked) drop("held off for a simulation");
      vTaskDelay(pdMS_TO_TICKS(100));
      continue;
    }

    if (!linked) {
      // A command for a pad that is not there is answered at once.
      Command command;
      while (xQueueReceive(commands, &command, 0) == pdTRUE) run(command);
      if (chosenAddr.length() > 0 && !scanning() && static_cast<int32_t>(millis() - nextAttemptMs) >= 0) tryLink();
      else vTaskDelay(pdMS_TO_TICKS(100));
      continue;
    }

    RawFrame raw;
    if (xQueueReceive(frames, &raw, pdMS_TO_TICKS(100)) == pdTRUE) handle(raw);
    Command command;
    if (xQueueReceive(commands, &command, 0) == pdTRUE) run(command);

    const uint32_t now = millis();
    const uint32_t silence = now - lastHeardMs;
    if (silence >= kGiveUpAfterMs) {
      setProblem("The treadmill stopped answering.");
      drop("nothing heard for 15 s");
      nextAttemptMs = millis() + 2000;
    } else if (silence >= kRearmAfterMs && (lastRearmMs == 0 || now - lastRearmMs >= kRearmAfterMs)) {
      lastRearmMs = now;
      logbook::add("Pad: nothing for 5 s, asking for its status again.");
      uint8_t frame[urevo::kMaxCommandLength];
      write(frame, urevo::buildSubscribe(frame));
    }
    if (now - lastRssiMs >= 5000) {
      lastRssiMs = now;
      const int rssi = client->getRssi();
      Guard guard;
      shared.rssi = rssi;
    }
  }
}

}  // namespace

void begin() {
  lock = xSemaphoreCreateMutex();
  frames = xQueueCreate(32, sizeof(RawFrame));
  commands = xQueueCreate(4, sizeof(Command));
  results = xQueueCreate(4, sizeof(Result));
  xTaskCreatePinnedToCore(task, "pad", 8192, nullptr, 2, nullptr, 0);
}

Status status() {
  Guard guard;
  return shared;
}

uint32_t version() { return sharedVersion; }

void startScan() { scanRequested = true; }

std::vector<Found> found() {
  Guard guard;
  std::vector<Found> copy = foundList;
  std::sort(copy.begin(), copy.end(), [](const Found& a, const Found& b) {
    if ((a.kind.length() > 0) != (b.kind.length() > 0)) return a.kind.length() > 0;
    return a.rssi > b.rssi;
  });
  return copy;
}

void command(uint32_t id, Op op, float kmh) {
  const Command c{id, op, kmh};
  if (xQueueSend(commands, &c, 0) != pdTRUE) {
    Result result{};
    result.id = id;
    strlcpy(result.error, "The bridge is still busy with the last command.", sizeof result.error);
    xQueueSend(results, &result, 0);
  }
}

bool takeResult(Result& out) { return xQueueReceive(results, &out, 0) == pdTRUE; }

void holdOff(bool on) { held_off = on; }

}  // namespace pad
