#ifndef STATUSDECK_POWER_H
#define STATUSDECK_POWER_H

#include <IOKit/pwr_mgt/IOPM.h>

// IOPM's function-like macro cannot be imported directly by Swift.
static inline uint32_t SDClamshellStateChangeMessage(void) {
    return kIOPMMessageClamshellStateChange;
}

#endif
