// Test-only XInput source. The test process resolves the launcher's import to this DLL.
#include <windows.h>
#include <xinput.h>

static WORD buttons;
static DWORD samples;

__declspec(dllexport) void SetButtons(WORD held) {
  buttons = held;
}

__declspec(dllexport) DWORD SampleCount(void) {
  return samples;
}

DWORD WINAPI XInputGetState(DWORD index, XINPUT_STATE* state) {
  if (index != 0) {
    return ERROR_DEVICE_NOT_CONNECTED;
  }
  ZeroMemory(state, sizeof(*state));
  state->Gamepad.wButtons = buttons;
  ++samples;
  return ERROR_SUCCESS;
}
