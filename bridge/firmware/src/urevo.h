// The Urevo walking pad's own protocol on service FFF0, ported from src/Tread.Drivers.Urevo (UrevoProtocol.cs,
// UrevoChecksum.cs, CounterUnwrap.cs), which holds what was measured and what was guessed. No I/O here.
//
// A frame is 02 <type> <payload> <ck> 03 with ck = (sum of covered bytes & 0xFF) ^ 0x5A. Which bytes are covered
// depends on the firmware. There is no byte stuffing: one notification is exactly one frame.
#pragma once
#include <stddef.h>
#include <stdint.h>

namespace urevo {

// The belt's state, numbered as the wire protocol to Tread numbers it (see ../../README.md).
enum class Belt : uint8_t { Unknown = 0, Idle = 1, Starting = 2, Running = 3, Stopping = 4, Paused = 5 };

enum class Coverage : uint8_t { FromStart = 0, FromType = 1, FromPayload = 2 };

struct Rules {
  Coverage fullStatus;
  Coverage shortStatus;
};

constexpr Rules kUrtm028{Coverage::FromPayload, Coverage::FromType};
constexpr Rules kUrtm030{Coverage::FromType, Coverage::FromType};
constexpr Rules kE1L{Coverage::FromStart, Coverage::FromStart};

constexpr size_t kFullStatusLength = 19;
constexpr uint8_t kStatusType = 0x51, kQueryType = 0x50, kCommandType = 0x53, kSwitchType = 0x40;
constexpr uint8_t kStartCommand = 0x01, kSpeedCommand = 0x02, kEndCommand = 0x03, kResumeCommand = 0x09, kPauseCommand = 0x0A;

// The rules of a known model by any name it goes by; false when it is not known and they must be learnt.
bool rulesForModel(const char* name, Rules& out);

uint8_t checksum(const uint8_t* covered, size_t length);
bool isFramed(const uint8_t* frame, size_t length);
bool hasValidChecksum(const uint8_t* frame, size_t length, Coverage coverage);
Coverage coverageFor(const Rules& rules, const uint8_t* frame, size_t length);
Belt mapState(uint8_t raw);

// Learns the checksum coverage of an unknown model from its status frames: the coverage that validates three
// frames of a kind in a row is kept. Until then frames of that kind are not passed on.
class Learner {
 public:
  // The coverage to read this status frame with; false while its kind is still being learnt.
  bool learn(const uint8_t* frame, size_t length, Coverage& out);

 private:
  struct Kind {
    bool locked = false;
    Coverage coverage = Coverage::FromType;
    Coverage streaking = Coverage::FromType;
    int streak = 0;
  };
  Kind full_, brief_;
};

enum class FrameKind : uint8_t { Invalid, Status, Limits, Config, Ack, Other };

struct Frame {
  FrameKind kind = FrameKind::Invalid;
  // Status
  uint8_t rawState = 0;
  Belt state = Belt::Unknown;
  bool hasCountdown = false;
  uint8_t countdown = 0;
  bool hasReadout = false;
  uint16_t speedTenths = 0, durationSeconds = 0, distanceHundredths = 0, energyTenths = 0, steps = 0;
  // Limits
  uint8_t maxTenths = 0, minTenths = 0;
  // Config
  uint8_t flags = 0;
  // Ack
  uint8_t command = 0;
};

// Decodes a frame whose checksum has been checked.
Frame decode(const uint8_t* frame, size_t length);

// The frames the bridge can send, and nothing else: reads and the five belt commands. As in the app's driver there
// is on purpose no builder for the units, light or half-screen toggles or for firmware-update (0x10) frames.
size_t buildSubscribe(uint8_t* out);
size_t buildQueryLimits(uint8_t* out);
size_t buildQueryConfig(uint8_t* out);
size_t buildStart(uint8_t* out);
size_t buildResume(uint8_t* out);
size_t buildPause(uint8_t* out);
size_t buildEnd(uint8_t* out);
size_t buildSetSpeed(uint8_t* out, uint16_t tenths);
constexpr size_t kMaxCommandLength = 16;

// Undoes the wrap of the pad's 16-bit counters within one session.
class Unwrap {
 public:
  void reset();
  void apply(const Frame& raw, uint32_t& duration, uint32_t& energy, uint32_t& steps);

 private:
  bool has_ = false;
  uint16_t duration_ = 0, energy_ = 0, steps_ = 0, distance_ = 0;
  uint32_t durationOffset_ = 0, energyOffset_ = 0, stepsOffset_ = 0;
};

}  // namespace urevo
