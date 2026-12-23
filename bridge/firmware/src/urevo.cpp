#include "urevo.h"

#include <ctype.h>
#include <string.h>

namespace urevo {

namespace {

constexpr uint8_t kStx = 0x02, kEtx = 0x03;

bool containsIgnoreCase(const char* text, const char* what) {
  if (text == nullptr) return false;
  const size_t n = strlen(what);
  for (const char* p = text; *p != 0; p++) {
    size_t i = 0;
    while (i < n && p[i] != 0 && toupper(static_cast<unsigned char>(p[i])) == what[i]) i++;
    if (i == n) return true;
  }
  return false;
}

uint16_t u16(const uint8_t* p) { return static_cast<uint16_t>(p[0] | (p[1] << 8)); }

// A short frame carries no counters, so it can only say "no session" (or count down).
Belt shortState(uint8_t raw) { return mapState(raw) == Belt::Idle ? Belt::Idle : Belt::Unknown; }

size_t build(uint8_t* out, uint8_t type, const uint8_t* payload, size_t length) {
  out[0] = kStx;
  out[1] = type;
  if (length > 0) memcpy(out + 2, payload, length);
  out[2 + length] = checksum(out + 1, length + 1);
  out[3 + length] = kEtx;
  return length + 4;
}

bool wrapped(uint16_t before, uint16_t after) { return before >= 49152 && after < 16384; }

}  // namespace

bool rulesForModel(const char* name, Rules& out) {
  if (containsIgnoreCase(name, "URTM028") || containsIgnoreCase(name, "E3S")) {
    out = kUrtm028;
    return true;
  }
  if (containsIgnoreCase(name, "URTM030")) {
    out = kUrtm030;
    return true;
  }
  if (containsIgnoreCase(name, "URTM041") || containsIgnoreCase(name, "E1L")) {
    out = kE1L;
    return true;
  }
  return false;
}

uint8_t checksum(const uint8_t* covered, size_t length) {
  unsigned sum = 0;
  for (size_t i = 0; i < length; i++) sum += covered[i];
  return static_cast<uint8_t>((sum & 0xFF) ^ 0x5A);
}

bool isFramed(const uint8_t* frame, size_t length) { return length >= 4 && frame[0] == kStx && frame[length - 1] == kEtx; }

bool hasValidChecksum(const uint8_t* frame, size_t length, Coverage coverage) {
  const size_t from = coverage == Coverage::FromStart ? 0 : coverage == Coverage::FromType ? 1 : 2;
  return length >= from + 2 && checksum(frame + from, length - 2 - from) == frame[length - 2];
}

Coverage coverageFor(const Rules& rules, const uint8_t* frame, size_t length) {
  if (length < 2 || frame[1] != kStatusType) return Coverage::FromType;
  return length == kFullStatusLength ? rules.fullStatus : rules.shortStatus;
}

Belt mapState(uint8_t raw) {
  switch (raw) {
    // 0x01 is the summary a pad shows for a few seconds after a session ends, 0x06 the E1L's standby: over.
    case 0x00:
    case 0x01:
    case 0x06: return Belt::Idle;
    case 0x02: return Belt::Starting;
    case 0x03: return Belt::Running;
    case 0x04: return Belt::Stopping;
    case 0x0A: return Belt::Paused;
    default: return Belt::Unknown;
  }
}

bool Learner::learn(const uint8_t* frame, size_t length, Coverage& out) {
  Kind& kind = length == kFullStatusLength ? full_ : brief_;
  if (kind.locked) {
    out = kind.coverage;
    return true;
  }
  static const Coverage candidates[] = {Coverage::FromPayload, Coverage::FromType, Coverage::FromStart};
  bool fits = false;
  Coverage fit = Coverage::FromType;
  for (Coverage candidate : candidates) {
    if (hasValidChecksum(frame, length, candidate)) {
      fits = true;
      fit = candidate;
    }
  }
  if (!fits) {
    kind.streak = 0;
    return false;
  }
  kind.streak = (kind.streak > 0 && kind.streaking == fit) ? kind.streak + 1 : 1;
  kind.streaking = fit;
  if (kind.streak < 3) return false;
  kind.locked = true;
  kind.coverage = fit;
  out = fit;
  return true;
}

Frame decode(const uint8_t* frame, size_t length) {
  Frame f;
  const uint8_t type = frame[1];
  const uint8_t* payload = frame + 2;
  const size_t n = length - 4;
  f.kind = FrameKind::Other;
  if (type == kStatusType) {
    if (n == 1) {
      f.kind = FrameKind::Status;
      f.rawState = payload[0];
      f.state = shortState(payload[0]);
    } else if (n == 2) {
      f.kind = FrameKind::Status;
      f.rawState = payload[0];
      if (payload[0] == 0x02) {
        f.state = Belt::Starting;
        f.hasCountdown = true;
        f.countdown = payload[1];
      } else {
        f.state = shortState(payload[0]);
      }
    } else if (n == kFullStatusLength - 4) {
      f.kind = FrameKind::Status;
      f.rawState = payload[0];
      f.state = mapState(payload[0]);
      f.hasReadout = true;
      f.speedTenths = u16(payload + 1);
      f.durationSeconds = u16(payload + 3);
      f.distanceHundredths = u16(payload + 5);
      f.energyTenths = u16(payload + 7);
      f.steps = u16(payload + 9);
    }
  } else if (type == kQueryType && n == 3 && payload[0] == 0x02) {
    f.kind = FrameKind::Limits;
    f.maxTenths = payload[1];
    f.minTenths = payload[2];
  } else if (type == kQueryType && (n == 4 || n == 5) && payload[0] == 0x03) {
    f.kind = FrameKind::Config;
    f.flags = payload[3];
  } else if (type == kCommandType && n >= 1) {
    f.kind = FrameKind::Ack;
    f.command = payload[0];
  }
  return f;
}

size_t buildSubscribe(uint8_t* out) { return build(out, kStatusType, nullptr, 0); }

size_t buildQueryLimits(uint8_t* out) {
  const uint8_t payload[] = {0x02};
  return build(out, kQueryType, payload, sizeof payload);
}

size_t buildQueryConfig(uint8_t* out) {
  const uint8_t payload[] = {0x03};
  return build(out, kQueryType, payload, sizeof payload);
}

size_t buildStart(uint8_t* out) {
  // 53 01 and eight zero bytes: the pad takes no user data in them.
  const uint8_t payload[] = {kStartCommand, 0, 0, 0, 0, 0, 0, 0, 0};
  return build(out, kCommandType, payload, sizeof payload);
}

size_t buildResume(uint8_t* out) {
  const uint8_t payload[] = {kResumeCommand};
  return build(out, kCommandType, payload, sizeof payload);
}

size_t buildPause(uint8_t* out) {
  const uint8_t payload[] = {kPauseCommand};
  return build(out, kCommandType, payload, sizeof payload);
}

size_t buildEnd(uint8_t* out) {
  const uint8_t payload[] = {kEndCommand};
  return build(out, kCommandType, payload, sizeof payload);
}

size_t buildSetSpeed(uint8_t* out, uint16_t tenths) {
  const uint8_t payload[] = {kSpeedCommand, static_cast<uint8_t>(tenths & 0xFF), static_cast<uint8_t>(tenths >> 8)};
  return build(out, kCommandType, payload, sizeof payload);
}

void Unwrap::reset() {
  has_ = false;
  durationOffset_ = energyOffset_ = stepsOffset_ = 0;
}

void Unwrap::apply(const Frame& raw, uint32_t& duration, uint32_t& energy, uint32_t& steps) {
  if (has_) {
    if (wrapped(duration_, raw.durationSeconds) && raw.distanceHundredths >= distance_) {
      durationOffset_ += 65536;
    } else if (raw.durationSeconds < duration_) {
      // Duration only falls when the pad opened a new session.
      reset();
    }
    if (has_) {
      if (wrapped(energy_, raw.energyTenths)) energyOffset_ += 65536;
      if (wrapped(steps_, raw.steps)) stepsOffset_ += 65536;
    }
  }
  has_ = true;
  duration_ = raw.durationSeconds;
  energy_ = raw.energyTenths;
  steps_ = raw.steps;
  distance_ = raw.distanceHundredths;
  duration = raw.durationSeconds + durationOffset_;
  energy = raw.energyTenths + energyOffset_;
  steps = raw.steps + stepsOffset_;
}

}  // namespace urevo
