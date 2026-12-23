// The link to Tread: a WebSocket the bridge opens to Tread's network port. Readings go up (the backlog first, then
// each as it comes), acknowledgements and belt commands come down. Runs in its own task. The protocol is described
// in ../../README.md.
#pragma once
#include "common.h"

namespace uplink {

struct Status {
  bool configured = false;  // a server address and token are set
  bool connected = false;   // the WebSocket is up
  bool open = false;        // Tread is recording from this bridge now
  String problem;
  uint32_t connectedSinceMs = 0;
  uint32_t lastAckMs = 0;
  uint32_t sent = 0;        // readings sent since boot
};

void begin();
Status status();

// Tread is taking readings as they come: nothing needs to go to flash, and none should be thinned out.
bool live();

}  // namespace uplink
