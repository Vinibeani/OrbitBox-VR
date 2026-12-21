// Which Cardboard viewer to draw for, and who owns its bytes.
#pragma once

#include <cstdint>

// From cardboard.h, which the tests do not have.
extern "C" {
void CardboardQrCode_getSavedDeviceParams(uint8_t **encoded_device_params, int *size);
void CardboardQrCode_getCardboardV1DeviceParams(uint8_t **encoded_device_params, int *size);
void CardboardQrCode_destroy(const uint8_t *encoded_device_params);
}

namespace orbitbox {

// Calls use(bytes, size) with the viewer saved by the QR scanner, or with Google's Cardboard V1 when
// none was saved: a generic profile beats the black screen of issue #453.
template <class Use> void withSavedViewer(Use use) {
    uint8_t *buffer = nullptr;
    int size = 0;
    CardboardQrCode_getSavedDeviceParams(&buffer, &size);
    if (size > 0) {
        use(buffer, size);
        CardboardQrCode_destroy(buffer);
        return;
    }
    if (buffer) CardboardQrCode_destroy(buffer);
    // Unlike the saved one this buffer belongs to the SDK: freeing it crashes the next call.
    CardboardQrCode_getCardboardV1DeviceParams(&buffer, &size);
    use(buffer, size);
}

}   // namespace orbitbox
