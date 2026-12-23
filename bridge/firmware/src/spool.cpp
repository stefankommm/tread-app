#include "spool.h"

#include <LittleFS.h>
#include <Preferences.h>
#include <algorithm>
#include <vector>

namespace spool {

namespace {

constexpr const char* kFolder = "/q";
// A segment file holds this many readings at most (about 29 KB), so that acknowledged ones free flash soon.
constexpr uint32_t kSegmentReadings = 1024;
// About 1.1 MB of the 1.5 MB partition: some 11 hours of walking at a reading a second. Past it the oldest go.
constexpr uint32_t kMaxFlashReadings = 40000;
// The memory's share. Past kFlushAt they go to flash even while Tread seems to be taking them.
constexpr size_t kTailMax = 400;
constexpr size_t kFlushAt = 200;
// While Tread is not taking them: written once this many wait, or the oldest has waited this long. A power cut
// loses at most that.
constexpr size_t kOfflineFlushAt = 30;
constexpr uint32_t kOfflineFlushAfterMs = 20000;
constexpr uint32_t kPersistAckEvery = 256;

struct Segment {
  uint32_t first;
  uint32_t count;
  uint64_t firstAtMs;
  bool sealed;  // found at boot: never appended to (its last record may be cut short)
};

SemaphoreHandle_t lock = nullptr;
std::vector<Segment> segments;  // ascending
std::vector<Reading> tail;      // sequence numbers [tailBase, tailBase + tail.size())
uint32_t tailBase = 0;
uint32_t ackedSeq = 0;
uint32_t persistedAck = 0;
uint32_t droppedCount = 0;
uint32_t tailSinceMs = 0;  // when the oldest reading now in memory was added
bool ready = false;

struct Guard {
  Guard() { xSemaphoreTake(lock, portMAX_DELAY); }
  ~Guard() { xSemaphoreGive(lock); }
};

String pathOf(uint32_t first) {
  char name[24];
  snprintf(name, sizeof name, "%s/%08x", kFolder, static_cast<unsigned>(first));
  return name;
}

void persistAck() {
  if (persistedAck == ackedSeq) return;
  Preferences p;
  p.begin("spool", false);
  p.putUInt("ack", ackedSeq);
  p.end();
  persistedAck = ackedSeq;
}

uint32_t flashCount() {
  uint32_t total = 0;
  for (const Segment& s : segments) total += s.count;
  return total;
}

uint32_t lowest() { return segments.empty() ? tailBase : segments.front().first; }

void dropAcknowledgedSegments() {
  bool removed = false;
  while (!segments.empty() && segments.front().first + segments.front().count <= ackedSeq) {
    LittleFS.remove(pathOf(segments.front().first));
    segments.erase(segments.begin());
    removed = true;
  }
  if (removed || (!segments.empty() && ackedSeq - persistedAck >= kPersistAckEvery)) persistAck();
}

// Writes the readings in memory whose time is known to flash. Under the lock.
void flush() {
  size_t n = 0;
  while (n < tail.size() && (tail[n].state & kUnsynced) == 0) n++;
  if (n == 0) return;

  size_t written = 0;
  while (written < n) {
    if (segments.empty() || segments.back().sealed || segments.back().count >= kSegmentReadings) {
      segments.push_back(Segment{tailBase + static_cast<uint32_t>(written), 0, tail[written].atMs, false});
    }
    Segment& segment = segments.back();
    const size_t room = kSegmentReadings - segment.count;
    const size_t take = std::min(room, n - written);
    File file = LittleFS.open(pathOf(segment.first), segment.count == 0 ? "w" : "a");
    const size_t bytes = file ? file.write(reinterpret_cast<const uint8_t*>(&tail[written]), take * sizeof(Reading)) : 0;
    if (file) file.close();
    if (bytes != take * sizeof(Reading)) {
      // The flash is full or failing: what could not be written stays in memory, and the segment is closed so that
      // nothing is appended after a record cut short.
      logbook::add("Spool: writing to flash failed (%u of %u bytes).", static_cast<unsigned>(bytes), static_cast<unsigned>(take * sizeof(Reading)));
      segment.count += bytes / sizeof(Reading);
      segment.sealed = true;
      written += bytes / sizeof(Reading);
      if (segment.count == 0) {
        LittleFS.remove(pathOf(segment.first));
        segments.pop_back();
      }
      break;
    }
    segment.count += take;
    written += take;
  }
  tail.erase(tail.begin(), tail.begin() + written);
  tailBase += written;
  tailSinceMs = millis();

  while (flashCount() > kMaxFlashReadings && segments.size() > 1) {
    const Segment oldest = segments.front();
    LittleFS.remove(pathOf(oldest.first));
    segments.erase(segments.begin());
    const uint32_t end = oldest.first + oldest.count;
    if (ackedSeq < end) {
      droppedCount += end - std::max(ackedSeq, oldest.first);
      ackedSeq = end;
    }
    logbook::add("Spool: full, the oldest %u readings were dropped.", static_cast<unsigned>(oldest.count));
  }
}

}  // namespace

void begin() {
  lock = xSemaphoreCreateMutex();
  tail.reserve(kTailMax);
  if (!LittleFS.begin(true)) {
    logbook::add("Spool: the flash file system could not be opened; readings are kept in memory only.");
  } else {
    LittleFS.mkdir(kFolder);
    File folder = LittleFS.open(kFolder);
    for (File file = folder.openNextFile(); file; file = folder.openNextFile()) {
      // With or without the folder, depending on the core's version.
      const String name = file.name();
      const uint32_t first = strtoul(name.c_str() + name.lastIndexOf('/') + 1, nullptr, 16);
      const uint32_t count = file.size() / sizeof(Reading);
      Reading head{};
      if (count > 0) file.read(reinterpret_cast<uint8_t*>(&head), sizeof head);
      file.close();
      if (count == 0) {
        LittleFS.remove(pathOf(first));
        continue;
      }
      segments.push_back(Segment{first, count, head.atMs, true});
    }
    std::sort(segments.begin(), segments.end(), [](const Segment& a, const Segment& b) { return a.first < b.first; });
  }
  Preferences p;
  p.begin("spool", true);
  ackedSeq = persistedAck = p.getUInt("ack", 0);
  p.end();
  if (segments.empty()) {
    tailBase = ackedSeq;
  } else {
    tailBase = segments.back().first + segments.back().count;
    ackedSeq = std::min(std::max(ackedSeq, segments.front().first), tailBase);
    dropAcknowledgedSegments();
  }
  ready = true;
  logbook::add("Spool: %u readings waiting in flash.", static_cast<unsigned>(flashCount()));
}

void push(const Reading& reading) {
  if (!ready) return;
  Guard guard;
  if (tail.size() >= kTailMax) {
    flush();
    if (tail.size() >= kTailMax) {
      // Nothing could be written (the clock was never set, or the flash fails): the oldest in memory goes. Those
      // have not been sent, so the ones after it simply take its place.
      tail.erase(tail.begin());
      droppedCount++;
    }
  }
  if (tail.empty()) tailSinceMs = millis();
  tail.push_back(reading);
}

size_t read(uint32_t& from, Reading* out, size_t max) {
  if (!ready || max == 0) return 0;
  Guard guard;
  if (from < lowest()) from = lowest();
  if (from < tailBase) {
    for (const Segment& segment : segments) {
      if (segment.first + segment.count <= from) continue;
      if (from < segment.first) from = segment.first;
      const uint32_t offset = from - segment.first;
      const size_t take = std::min<size_t>(max, segment.count - offset);
      File file = LittleFS.open(pathOf(segment.first), "r");
      if (!file) return 0;
      file.seek(offset * sizeof(Reading));
      const size_t bytes = file.read(reinterpret_cast<uint8_t*>(out), take * sizeof(Reading));
      file.close();
      return bytes / sizeof(Reading);
    }
    from = tailBase;
  }
  size_t n = 0;
  for (size_t i = from - tailBase; i < tail.size() && n < max; i++) {
    if (tail[i].state & kUnsynced) break;
    out[n++] = tail[i];
  }
  return n;
}

void ack(uint32_t below) {
  if (!ready) return;
  Guard guard;
  const uint32_t end = tailBase + tail.size();
  if (below > end) below = end;
  if (below <= ackedSeq) return;
  ackedSeq = below;
  dropAcknowledgedSegments();
  if (segments.empty() && ackedSeq > tailBase) {
    tail.erase(tail.begin(), tail.begin() + (ackedSeq - tailBase));
    tailBase = ackedSeq;
    tailSinceMs = millis();
  }
}

void tick(bool live) {
  if (!ready) return;
  Guard guard;
  if (tail.empty()) return;
  const bool waited = millis() - tailSinceMs >= kOfflineFlushAfterMs;
  if (tail.size() >= kFlushAt || (!live && (tail.size() >= kOfflineFlushAt || waited))) flush();
}

void clockSynced() {
  if (!ready) return;
  Guard guard;
  const int64_t offset = clk::uptimeOffsetMs();
  for (Reading& reading : tail) {
    if ((reading.state & kUnsynced) == 0) continue;
    reading.atMs = static_cast<uint64_t>(static_cast<int64_t>(reading.atMs) + offset);
    reading.state &= ~kUnsynced;
  }
}

uint32_t acked() {
  Guard guard;
  return ackedSeq;
}

uint32_t next() {
  Guard guard;
  return tailBase + tail.size();
}

uint32_t pending() {
  Guard guard;
  return tailBase + tail.size() - ackedSeq;
}

uint32_t onFlash() {
  Guard guard;
  if (segments.empty()) return 0;
  return tailBase - std::max(ackedSeq, segments.front().first);
}

uint32_t dropped() { return droppedCount; }

uint64_t oldestPendingMs() {
  Guard guard;
  if (!segments.empty()) return segments.front().firstAtMs;
  if (tail.empty() || (tail.front().state & kUnsynced)) return 0;
  return tail.front().atMs;
}

}  // namespace spool
