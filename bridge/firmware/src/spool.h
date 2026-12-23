// The readings waiting to reach Tread, in order, each with a sequence number.
//
// The newest are in memory. While Tread takes them as they come they never touch the flash; when it does not (the
// computer is off, the Wi-Fi is down), they are written to LittleFS in segments and stay there across restarts and
// power cuts until Tread has acknowledged them.
#pragma once
#include "common.h"

namespace spool {

void begin();

// Adds a reading and gives it the next sequence number. From any task.
void push(const Reading& reading);

// Up to max readings starting at sequence number from, which is moved up when older ones are gone. Returns how many.
size_t read(uint32_t& from, Reading* out, size_t max);

// Tread has everything below this sequence number.
void ack(uint32_t below);

// Called often from the main loop: writes the memory's readings to flash when Tread is not taking them.
void tick(bool live);

// The clock was set: readings taken before get their real time.
void clockSynced();

uint32_t acked();
uint32_t next();
uint32_t pending();       // readings Tread does not have yet
uint32_t onFlash();       // of them, how many are in flash
uint32_t dropped();       // readings lost because the spool was full
uint64_t oldestPendingMs(); // when the oldest waiting reading was taken; 0 when none or not known

}  // namespace spool
