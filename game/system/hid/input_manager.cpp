#include "input_manager.h"

#include <algorithm>
#include <atomic>
#include <cmath>

#include "input_manager.h"
#include "sdl_util.h"

#include "common/global_profiler/GlobalProfiler.h"
#include "common/log/log.h"
#include "common/util/Assert.h"
#include "common/util/FileUtil.h"

#include "game/graphics/gfx.h"
#include "game/graphics/pipelines/opengl.h"
#include "game/runtime.h"

#include "third-party/SDL/include/SDL3/SDL_hints.h"
#include "third-party/imgui/imgui.h"

InputManager::InputManager(SDL_Window* window)
    : m_window(window),
      // Load user settings
      m_settings(std::make_shared<game_settings::InputSettings>(game_settings::InputSettings())) {
  prof().instant_event("ROOT");
  {
    auto p = scoped_prof("input_manager::init");
    m_settings->load_settings();
#ifdef WIN32
    if (!SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_PS3_SIXAXIS_DRIVER, "1")) {
      sdl_util::log_error("Unable to set SDL_HINT_JOYSTICK_HIDAPI_PS3_SIXAXIS_DRIVER to true!");
    }
#else
    if (!SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_PS3, "1")) {
      sdl_util::log_error("Unable to set SDL_HINT_JOYSTICK_HIDAPI_PS3 to true!");
    }
#endif
    {
      auto p = scoped_prof("input_manager::init::sdl_init_subsystem");
      // initializing the controllers on startup can sometimes take a very long time
      // so we isolate that to here instead
      if (!SDL_InitSubSystem(SDL_INIT_GAMEPAD)) {
        sdl_util::log_error(
            "Could not initialize SDL Controller support, controllers will not work!");
      }
    }

    // Update to latest controller DB file
    std::string mapping_path =
        (file_util::get_jak_project_dir() / "game" / "assets" / "sdl_controller_db.txt").string();
    if (file_util::file_exists(mapping_path)) {
      SDL_AddGamepadMappingsFromFile(mapping_path.c_str());
    } else {
      lg::error("Could not find SDL Controller DB at path `{}`", mapping_path);
    }
    // Initialize atleast 2 ports, because that's normal for Jak
    // more will be allocated if more controllers are found
    m_data[0] = std::make_shared<PadData>();
    m_data[1] = std::make_shared<PadData>();
    m_keyboard = KeyboardDevice(m_settings);
    m_mouse = MouseDevice(m_window, m_settings);

    if (m_data.find(m_keyboard_and_mouse_port) == m_data.end()) {
      m_data[m_keyboard_and_mouse_port] = std::make_shared<PadData>();
    }
    m_command_binds = CommandBindingGroups();
    refresh_device_list();
    ignore_background_controller_events(false);
    hide_cursor(m_auto_hide_mouse);

    // ReJak's launcher says what Play was pressed with. Otherwise expect a connected controller.
    const char* used = SDL_getenv("REJAK_INPUT");
    const auto pad = m_controller_port_mapping.find(0);
    if (pad != m_controller_port_mapping.end() && !(used && std::string(used) == "keyboard")) {
      use_controller_prompts(m_available_controllers.at(pad->second)->instance_id());
    }
    refresh_prompts();
  }
}

InputManager::~InputManager() {
  prof().instant_event("ROOT");
  {
    auto p = scoped_prof("input_manager::destroy");
    for (auto& device : m_available_controllers) {
      device->close_device();
    }
    m_settings->save_settings();
  }
}

void InputManager::refresh_device_list() {
  prof().instant_event("ROOT");
  {
    auto p = scoped_prof("input_manager::refresh_device_list");
    // Let disconnected devices close after releasing the lock.
    decltype(m_available_controllers) previous_controllers;
    const std::lock_guard<std::mutex> lock(m_pad_mutex);
    // Reuse open pads by instance ID. Reopening a held controller can
    // make SDL forget its buttons and miss the eventual release.
    previous_controllers.swap(m_available_controllers);
    const auto previous_ports = std::exchange(m_controller_port_mapping, {});
    // Enumerate devices
    int num_joysticks = 0;
    auto joysticks = SDL_GetJoysticks(&num_joysticks);
    if (num_joysticks > 0) {
      for (int i = 0; i < num_joysticks; i++) {
        if (!SDL_IsGamepad(joysticks[i])) {
          continue;
        }
        const auto existing =
            std::find_if(previous_controllers.begin(), previous_controllers.end(),
                         [&](const auto& device) { return device->instance_id() == joysticks[i]; });
        auto controller = existing == previous_controllers.end()
                              ? std::make_shared<GameController>(joysticks[i], m_settings)
                              : *existing;
        if (!controller->is_loaded()) {
          lg::error("Unable to successfully connect to GameController with id {}, skipping", i);
          continue;
        }
        // A joystick (e.g. a flight stick) that isn't a gamepad or failed to open has
        // no entry in this vector. Only use the compacted index for pad routing.
        const int index = static_cast<int>(m_available_controllers.size());
        m_available_controllers.push_back(controller);
        // By default, controller port mapping is on a first-come-first-served basis
        //
        // However, we will use previously saved controller port mappings to take precedence
        // For example, if you previous set your PS5 controller to be port 0, then even
        // if another controller is detected first, the PS5 controller should be assigned as
        // expected.
        const auto mapping =
            m_settings->controller_port_mapping.try_emplace(controller->get_guid(), index);
        const int port = mapping.first->second;
        m_controller_port_mapping[port] = index;
        if (m_data.find(port) == m_data.end()) {
          m_data[port] = std::make_shared<PadData>();
        }
      }
      // If the controller that was last selected to be port 0 is around, prioritize it
      if (!m_settings->last_selected_controller_guid.empty()) {
        for (size_t i = 0; i < m_available_controllers.size(); i++) {
          const auto& controller_guid = m_available_controllers.at(i)->get_guid();
          if (controller_guid == m_settings->last_selected_controller_guid) {
            m_controller_port_mapping[0] = i;
            m_settings->controller_port_mapping[controller_guid] = 0;
            break;
          }
        }
      }
    }
    SDL_free(joysticks);
    for (const auto& [port, index] : previous_ports) {
      const auto current = m_controller_port_mapping.find(port);
      if (current == m_controller_port_mapping.end() ||
          m_available_controllers.at(current->second) != previous_controllers.at(index)) {
        // Drop only the old pad's pending taps. SDL releases its held inputs,
        // and the keyboard or mouse may be using this same port.
        m_data.at(port)->discard_gamepad_taps();
      }
    }
    if (m_available_controllers.empty()) {
      lg::warn(
          "No active game controllers could be found or loaded successfully - inputs will not "
          "work!");
      m_settings->_keyboard_temp_enabled = true;
    } else {
      lg::info("Found {} controllers", m_available_controllers.size());
      m_settings->_keyboard_temp_enabled = false;
    }
  }
}

void InputManager::enqueue_ignore_background_controller_events(const bool ignore) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({EEInputEventType::IGNORE_BACKGROUND_CONTROLLER_EVENTS, ignore, {}, {}, {}});
}

void InputManager::ignore_background_controller_events(const bool ignore) {
  m_ignore_background_controller_events = ignore;
  // TODO - ignoring return value (atleast log it)
  SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, ignore ? "0" : "1");
}

void InputManager::hide_cursor(const bool hide_cursor) {
  if (hide_cursor == m_mouse_currently_hidden) {
    return;
  }
  // NOTE - seems like an SDL bug, but the cursor will be visible / locked to the center of the
  // screen if you use the 'start menu' to exit the window / return to it (atleast in windowed mode)
  if (hide_cursor && !SDL_HideCursor()) {
    sdl_util::log_error("Unable to hide mouse cursor");
    return;
  }
  if (!hide_cursor && !SDL_ShowCursor()) {
    sdl_util::log_error("Unable to show mouse cursor");
    return;
  }
  m_mouse_currently_hidden = hide_cursor;
}

void InputManager::process_sdl_event(const SDL_Event& event) {
  // TODO - perhaps should handle `SDL_CONTROLLERDEVICEREMAPPED`?
  // Detect controller connections and disconnects
  if (sdl_util::is_any_event_type(event.type,
                                  {SDL_EVENT_GAMEPAD_ADDED, SDL_EVENT_GAMEPAD_REMOVED})) {
    lg::info("Controller added or removed. refreshing controller device list");
    refresh_device_list();
  }

  note_device(event);

  // Keyboard commands can change display modes, so their callbacks run outside the pad lock.
  // Assigning a bind runs no command, but rewrites bindings that the game thread reads.
  if (m_data.find(m_keyboard_and_mouse_port) != m_data.end()) {
    std::unique_lock<std::mutex> bind_lock(m_pad_mutex, std::defer_lock);
    if (m_waiting_for_bind) {
      bind_lock.lock();
    }
    m_keyboard.process_event(event, m_command_binds, m_data.at(m_keyboard_and_mouse_port),
                             m_waiting_for_bind);
  }
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (m_menu_active && !m_waiting_for_bind) {
    handle_menu_mouse(event);
  } else if (m_data.find(m_keyboard_and_mouse_port) != m_data.end()) {
    m_mouse.process_event(event, m_command_binds, m_data.at(m_keyboard_and_mouse_port),
                          m_waiting_for_bind);
  }

  // Send event to active controller device
  // This goes last so it takes precedence
  for (const auto& [port, controller_idx] : m_controller_port_mapping) {
    if (m_data.find(port) != m_data.end() && (int)m_available_controllers.size() > controller_idx) {
      m_available_controllers.at(controller_idx)
          ->process_event(event, m_command_binds, m_data.at(port), m_waiting_for_bind);
    }
  }

  // Clear the binding assignment if we got one
  if (m_waiting_for_bind && m_waiting_for_bind->assigned) {
    stop_waiting_for_bind();
    // NOTE - this is a total hack, but it's to prevent immediately re-assigning the "confirmation"
    // bind if you use a source that is polled
    // TODO: There's a correct way to do this....figure it out eventually
    m_skip_polling_for_n_frames = 60;
  }

  // Adjust mouse cursor visibility
  if (m_auto_hide_mouse) {
    if (event.type == SDL_EVENT_MOUSE_MOTION &&
        (m_menu_active || !m_mouse.is_camera_being_controlled())) {
      hide_cursor(false);
    } else if (event.type == SDL_EVENT_KEY_DOWN || event.type == SDL_EVENT_GAMEPAD_BUTTON_DOWN) {
      hide_cursor(true);
    }
  }
}

void InputManager::poll_keyboard_data() {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (is_keyboard_enabled() && m_skip_polling_for_n_frames <= 0 && !m_waiting_for_bind) {
    if (m_data.find(m_keyboard_and_mouse_port) != m_data.end()) {
      m_keyboard.poll_state(m_data.at(m_keyboard_and_mouse_port));
    }
  }
}

void InputManager::clear_keyboard_actions() {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (is_keyboard_enabled()) {
    if (m_data.find(m_keyboard_and_mouse_port) != m_data.end()) {
      m_keyboard.clear_actions(m_data.at(m_keyboard_and_mouse_port));
    }
  }
}

void InputManager::poll_mouse_data() {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (m_menu_active) {
    return;
  }
  if (m_wait_for_mouse_up) {
    // A click that closes a menu must not also punch or spin.
    m_wait_for_mouse_up = SDL_GetMouseState(nullptr, nullptr) != 0;
    if (m_wait_for_mouse_up) {
      return;
    }
  }
  if (m_mouse_enabled && m_skip_polling_for_n_frames <= 0 && !m_waiting_for_bind) {
    if (m_data.find(m_keyboard_and_mouse_port) != m_data.end()) {
      m_mouse.poll_state(m_data.at(m_keyboard_and_mouse_port));
    }
  }
}

void InputManager::clear_mouse_actions() {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (m_mouse_enabled && !m_waiting_for_bind) {
    if (m_data.find(m_keyboard_and_mouse_port) != m_data.end()) {
      m_mouse.clear_actions(m_data.at(m_keyboard_and_mouse_port));
    }
  }
}

void InputManager::use_controller_prompts(SDL_JoystickID id) {
  m_prompt_controller = id;
  switch (SDL_GetGamepadTypeForID(id)) {
    case SDL_GAMEPAD_TYPE_PS3:
    case SDL_GAMEPAD_TYPE_PS4:
    case SDL_GAMEPAD_TYPE_PS5:
      m_prompt_style = input_prompts::Style::PLAYSTATION;
      break;
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR:
      m_prompt_style = input_prompts::Style::NINTENDO;
      break;
    default:
      m_prompt_style = input_prompts::Style::XBOX;
      break;
  }
}

void InputManager::note_device(const SDL_Event& event) {
  // A worn stick can rest this far from its middle, and a bumped desk can move the mouse a little.
  constexpr int AXIS_USED = 12000;
  constexpr float MOUSE_USED = 40;
  constexpr u64 MOUSE_WINDOW_NS = 300'000'000;

  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  const auto is_players = [&](SDL_JoystickID id) {
    const auto pad = m_controller_port_mapping.find(0);
    return pad != m_controller_port_mapping.end() &&
           pad->second < (int)m_available_controllers.size() &&
           m_available_controllers.at(pad->second)->instance_id() == id;
  };
  switch (event.type) {
    case SDL_EVENT_KEY_DOWN:
      if (is_keyboard_enabled() && !event.key.repeat) {
        m_prompt_style = input_prompts::Style::KEYBOARD;
      }
      break;
    case SDL_EVENT_MOUSE_BUTTON_DOWN:
      if (m_mouse_enabled) {
        m_prompt_style = input_prompts::Style::KEYBOARD;
      }
      break;
    case SDL_EVENT_MOUSE_MOTION:
      if (m_mouse_enabled && (m_menu_active || m_mouse.is_camera_being_controlled())) {
        const u64 now = SDL_GetTicksNS();
        if (now - m_mouse_travel_since > MOUSE_WINDOW_NS) {
          m_mouse_travel_since = now;
          m_mouse_travel = 0;
        }
        m_mouse_travel += std::abs(event.motion.xrel) + std::abs(event.motion.yrel);
        if (m_mouse_travel > MOUSE_USED) {
          m_prompt_style = input_prompts::Style::KEYBOARD;
        }
      }
      break;
    case SDL_EVENT_GAMEPAD_BUTTON_DOWN:
      if (is_players(event.gbutton.which)) {
        use_controller_prompts(event.gbutton.which);
      }
      break;
    case SDL_EVENT_GAMEPAD_AXIS_MOTION:
      if (std::abs(int(event.gaxis.value)) > AXIS_USED && is_players(event.gaxis.which)) {
        use_controller_prompts(event.gaxis.which);
      }
      break;
    case SDL_EVENT_GAMEPAD_REMOVED:
      if (event.gdevice.which == m_prompt_controller) {
        m_prompt_style = input_prompts::Style::KEYBOARD;
      }
      break;
    default:
      break;
  }
}

void InputManager::refresh_prompts() {
  using input_prompts::Style;
  input_prompts::Device device;
  device.style = m_prompt_style;
  device.mouse_buttons = m_mouse_enabled;
  device.mouse_look = m_mouse.is_camera_being_controlled();
  device.include_mouse_alternates = (g_game_version == GameVersion::Jak2 || g_game_version == GameVersion::Jak3);
  const InputBindingGroups* controller = nullptr;
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (m_prompt_style != Style::KEYBOARD) {
    if (auto* pad = SDL_GetGamepadFromID(m_prompt_controller)) {
      device.type = SDL_GetGamepadType(pad);
      device.face = [pad](SDL_GamepadButton button) {
        return SDL_GetGamepadButtonLabel(pad, button);
      };
    }
    for (const auto& pad : m_available_controllers) {
      const auto binds = m_settings->controller_binds.find(pad->get_guid());
      if (pad->instance_id() == m_prompt_controller &&
          binds != m_settings->controller_binds.end()) {
        controller = &binds->second;
      }
    }
  }
  input_prompts::publish(input_prompts::read_bindings(
      device, controller, m_settings->keyboard_binds, m_settings->mouse_binds));
}

std::pair<float, float> InputManager::take_mouse_look() {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  return m_mouse.take_look();
}

// SDL coordinates are in window units. The game is centered in a pixel viewport,
// which can be smaller than the framebuffer on a letterboxed display.
void InputManager::handle_menu_mouse(const SDL_Event& event) {
  if (event.type == SDL_EVENT_WINDOW_FOCUS_LOST) {
    m_pointer = {};
    return;
  }
  if ((ImGui::GetCurrentContext() && ImGui::GetIO().WantCaptureMouse) ||
      m_skip_polling_for_n_frames > 0 || m_pointer.button) {
    return;
  }
  if (event.type == SDL_EVENT_MOUSE_WHEEL) {
    m_pointer.wheel =
        event.wheel.direction == SDL_MOUSEWHEEL_FLIPPED ? -event.wheel.y : event.wheel.y;
    return;
  }
  const bool motion = event.type == SDL_EVENT_MOUSE_MOTION;
  if (!motion &&
      (event.type != SDL_EVENT_MOUSE_BUTTON_DOWN ||
       (event.button.button != SDL_BUTTON_LEFT && event.button.button != SDL_BUTTON_RIGHT))) {
    return;
  }
  int w, h, pw, ph;
  const int dw = Gfx::g_global_settings.lbox_w, dh = Gfx::g_global_settings.lbox_h;
  if (!SDL_GetWindowSize(m_window, &w, &h) || !SDL_GetWindowSizeInPixels(m_window, &pw, &ph) ||
      w <= 0 || h <= 0 || dw <= 0 || dh <= 0) {
    return;
  }
  const float x = (motion ? event.motion.x : event.button.x) * pw / w - (pw - dw) / 2;
  const float y = (motion ? event.motion.y : event.button.y) * ph / h - (ph - dh) / 2;
  if (x < 0 || x >= dw || y < 0 || y >= dh) {
    m_pointer = {};
    return;
  }
  m_pointer.x = x / dw;
  m_pointer.y = y / dh;
  m_pointer.moved = true;
  if (!motion) {
    m_pointer.button = event.button.button == SDL_BUTTON_LEFT ? 1 : -1;
    hide_cursor(false);
  }
}

void InputManager::read_menu_pointer(bool active, float* out) {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  m_menu_requested = active;
  // Only deliver fresh motion, so a stationary pointer cannot undo keyboard navigation.
  if (active && m_menu_active && m_pointer.moved) {
    out[0] = m_pointer.x * 512.f;
    // The sequels' progress menus use the full 416-line NTSC coordinate space.
    out[1] = m_pointer.y * (g_game_version == GameVersion::Jak1 ? 224.f : 416.f);
    out[2] = float(m_pointer.button);
  }
  if (active && m_menu_active) {
    out[3] = m_pointer.wheel;
  }
  m_pointer = {};
}

void InputManager::finish_polling() {
  {
    const std::lock_guard<std::mutex> lock(m_pad_mutex);
    const bool active = m_menu_requested && m_mouse_enabled;
    if (m_menu_active != active) {
      m_menu_active = active;
      m_pointer = {};
      if (auto it = m_data.find(m_keyboard_and_mouse_port); it != m_data.end()) {
        m_mouse.clear_actions(it->second);
      }
      m_mouse.take_look();
      m_mouse.enable_relative_mode(!active && m_mouse.is_camera_being_controlled());
      m_wait_for_mouse_up = !active;
      hide_cursor(!active && m_auto_hide_mouse);
    }
  }
  refresh_prompts();
  m_skip_polling_for_n_frames--;
  if (m_skip_polling_for_n_frames < 0) {
    m_skip_polling_for_n_frames = 0;
  }
}

void InputManager::process_ee_events() {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  // Fully process any events from the EE
  while (!ee_event_queue.empty()) {
    const auto& evt = ee_event_queue.front();
    switch (evt.type) {
      case EEInputEventType::IGNORE_BACKGROUND_CONTROLLER_EVENTS:
        ignore_background_controller_events(std::get<bool>(evt.param1));
        break;
      case EEInputEventType::UPDATE_RUMBLE:
        controller_send_rumble(std::get<int>(evt.param1), std::get<u8>(evt.param2),
                               std::get<u8>(evt.param3));
        break;
      case EEInputEventType::SET_CONTROLLER_LED:
        set_controller_led(std::get<int>(evt.param1), std::get<u8>(evt.param2),
                           std::get<u8>(evt.param3), std::get<u8>(evt.param4));
        break;
      case EEInputEventType::UPDATE_MOUSE_OPTIONS:
        update_mouse_options(std::get<bool>(evt.param1), std::get<bool>(evt.param2),
                             std::get<bool>(evt.param3));
        break;
      case EEInputEventType::SET_AUTO_HIDE_MOUSE:
        set_auto_hide_mouse(std::get<bool>(evt.param1));
        break;
      case EEInputEventType::CONTROLLER_CLEAR_TRIGGER_EFFECT:
        controller_clear_trigger_effect(
            std::get<int>(evt.param1),
            std::get<dualsense_effects::TriggerEffectOption>(evt.param2));
        break;
      case EEInputEventType::CONTROLLER_SEND_TRIGGER_EFFECT_FEEDBACK:
        controller_send_trigger_effect_feedback(
            std::get<int>(evt.param1), std::get<dualsense_effects::TriggerEffectOption>(evt.param2),
            std::get<u8>(evt.param3), std::get<u8>(evt.param4));
        break;
      case EEInputEventType::CONTROLLER_SEND_TRIGGER_EFFECT_VIBRATE:
        controller_send_trigger_effect_vibrate(
            std::get<int>(evt.param1), std::get<dualsense_effects::TriggerEffectOption>(evt.param2),
            std::get<u8>(evt.param3), std::get<u8>(evt.param4), std::get<u8>(evt.param5));
        break;
      case EEInputEventType::CONTROLLER_SEND_TRIGGER_EFFECT_WEAPON:
        controller_send_trigger_effect_weapon(
            std::get<int>(evt.param1), std::get<dualsense_effects::TriggerEffectOption>(evt.param2),
            std::get<u8>(evt.param3), std::get<u8>(evt.param4), std::get<u8>(evt.param5));
        break;
      case EEInputEventType::CONTROLLER_SEND_TRIGGER_RUMBLE:
        controller_send_trigger_rumble(std::get<int>(evt.param1), std::get<u16>(evt.param2),
                                       std::get<u16>(evt.param3), std::get<u32>(evt.param4));
        break;
      case EEInputEventType::SET_TRIGGER_EFFECTS_ENABLED:
        set_trigger_effects_enabled(std::get<bool>(evt.param1));
        break;
    }
    ee_event_queue.pop();
  }
}

void InputManager::register_command(const CommandBinding::Source source,
                                    const CommandBinding bind) {
  switch (source) {
    case CommandBinding::Source::CONTROLLER:
      if (m_command_binds.controller_binds.find(bind.host_key) ==
          m_command_binds.controller_binds.end()) {
        m_command_binds.controller_binds[bind.host_key] = {};
      }
      m_command_binds.controller_binds[bind.host_key].push_back(bind);
      break;
    case CommandBinding::Source::KEYBOARD:
      if (m_command_binds.keyboard_binds.find(bind.host_key) ==
          m_command_binds.keyboard_binds.end()) {
        m_command_binds.keyboard_binds[bind.host_key] = {};
      }
      m_command_binds.keyboard_binds[bind.host_key].push_back(bind);
      break;
    case CommandBinding::Source::MOUSE:
      if (m_command_binds.mouse_binds.find(bind.host_key) == m_command_binds.mouse_binds.end()) {
        m_command_binds.mouse_binds[bind.host_key] = {};
      }
      m_command_binds.mouse_binds[bind.host_key].push_back(bind);
      break;
  }
}

std::optional<PadSnapshot> InputManager::read_pad(int port) {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  const auto pad = m_data.find(port);
  if (pad == m_data.end()) {
    return {};
  }
  return pad->second->read();
}

std::string InputManager::get_controller_name(const int controller_id) {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if ((size_t)controller_id >= m_available_controllers.size()) {
    return "";
  }
  return m_available_controllers.at(controller_id)->get_name();
}

std::string InputManager::get_current_bind(const int port,
                                           const InputDeviceType device_type,
                                           const bool buttons,
                                           const int input_idx,
                                           const bool analog_for_minimum) {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  std::vector<InputBindingInfo> binding_info;
  switch (device_type) {
    case InputDeviceType::CONTROLLER:
      if (m_controller_port_mapping.find(port) != m_controller_port_mapping.end() &&
          m_controller_port_mapping.at(port) < (int)m_available_controllers.size() &&
          m_settings->controller_binds.find(
              m_available_controllers.at(m_controller_port_mapping.at(port))->get_guid()) !=
              m_settings->controller_binds.end()) {
        binding_info =
            m_settings->controller_binds
                .at(m_available_controllers.at(m_controller_port_mapping.at(port))->get_guid())
                .lookup_button_binds((PadData::ButtonIndex)input_idx);
      }
      break;
    case InputDeviceType::KEYBOARD:
      if (!buttons) {
        binding_info = m_settings->keyboard_binds.lookup_analog_binds(
            (PadData::AnalogIndex)input_idx, analog_for_minimum);
      } else {
        binding_info =
            m_settings->keyboard_binds.lookup_button_binds((PadData::ButtonIndex)input_idx);
      }
      break;
    case InputDeviceType::MOUSE:
      binding_info = m_settings->mouse_binds.lookup_button_binds((PadData::ButtonIndex)input_idx);
      break;
  }
  if (binding_info.empty()) {
    return "";
  }
  return binding_info.front().host_name;
}

int InputManager::get_controller_index(const int port) {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (m_controller_port_mapping.find(port) == m_controller_port_mapping.end()) {
    return 0;
  }
  return m_controller_port_mapping.at(port);
}

void InputManager::set_controller_for_port(const int controller_id, const int port) {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (controller_id < 0 || controller_id >= (int)m_available_controllers.size() ||
      m_data.find(port) == m_data.end()) {
    return;
  }
  clear_inputs_locked();
  auto& controller = m_available_controllers.at(controller_id);
  m_controller_port_mapping[port] = controller_id;
  m_settings->controller_port_mapping[controller->get_guid()] = port;
  // NOTE - only tracking port 0 for now
  if (port == 0) {
    m_settings->last_selected_controller_guid = controller->get_guid();
  }
  m_settings->save_settings();
}

std::shared_ptr<GameController> InputManager::controller_for_port(int port) const {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  const auto mapping = m_controller_port_mapping.find(port);
  if (mapping == m_controller_port_mapping.end() ||
      static_cast<size_t>(mapping->second) >= m_available_controllers.size()) {
    return {};
  }
  return m_available_controllers.at(mapping->second);
}

bool InputManager::controller_has_led(const int port) {
  const auto controller = controller_for_port(port);
  return controller && controller->has_led();
}

bool InputManager::controller_has_rumble(const int port) {
  const auto controller = controller_for_port(port);
  return controller && controller->has_rumble();
}

bool InputManager::controller_has_pressure_sensitivity_support(const int port) {
  const auto controller = controller_for_port(port);
  return controller && controller->has_pressure_sensitivity_support();
}

bool InputManager::controller_has_trigger_effect_support(const int port) {
  const auto controller = controller_for_port(port);
  return controller && controller->has_trigger_effect_support();
}

int InputManager::controller_send_rumble(int port, u8 low_intensity, u8 high_intensity) {
  const auto controller = controller_for_port(port);
  return controller ? controller->send_rumble(low_intensity, high_intensity) : 0;
}

void InputManager::controller_send_trigger_rumble(const int port,
                                                  const u16 left_rumble,
                                                  const u16 right_rumble,
                                                  const u32 duration_ms) {
  if (const auto controller = controller_for_port(port)) {
    controller->send_trigger_rumble(left_rumble, right_rumble, duration_ms);
  }
}

void InputManager::controller_clear_trigger_effect(const int port,
                                                   dualsense_effects::TriggerEffectOption option) {
  if (const auto controller = controller_for_port(port)) {
    controller->clear_trigger_effect(option);
  }
}

void InputManager::controller_send_trigger_effect_feedback(
    const int port,
    dualsense_effects::TriggerEffectOption option,
    u8 position,
    u8 strength) {
  if (const auto controller = controller_for_port(port)) {
    controller->send_trigger_effect_feedback(option, position, strength);
  }
}

void InputManager::controller_send_trigger_effect_vibrate(
    const int port,
    dualsense_effects::TriggerEffectOption option,
    u8 position,
    u8 amplitude,
    u8 frequency) {
  if (const auto controller = controller_for_port(port)) {
    controller->send_trigger_effect_vibrate(option, position, amplitude, frequency);
  }
}

void InputManager::controller_send_trigger_effect_weapon(
    const int port,
    dualsense_effects::TriggerEffectOption option,
    u8 start_position,
    u8 end_position,
    u8 strength) {
  if (const auto controller = controller_for_port(port)) {
    controller->send_trigger_effect_weapon(option, start_position, end_position, strength);
  }
}

bool InputManager::set_trigger_effects_enabled(bool enabled) {
  controller_clear_trigger_effect(0, dualsense_effects::TriggerEffectOption::BOTH);
  return m_settings->enable_trigger_effects = enabled;
};

void InputManager::enqueue_set_controller_led(const int port,
                                              const u8 red,
                                              const u8 green,
                                              const u8 blue) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({EEInputEventType::SET_CONTROLLER_LED, port, red, green, blue});
}

void InputManager::set_controller_led(const int port, const u8 red, const u8 green, const u8 blue) {
  if (const auto controller = controller_for_port(port)) {
    controller->set_led(red, green, blue);
  }
}

void InputManager::enqueue_update_rumble(const int port,
                                         const u8 low_intensity,
                                         const u8 high_intensity) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({EEInputEventType::UPDATE_RUMBLE, port, low_intensity, high_intensity, {}});
}

void InputManager::enable_keyboard(const bool enabled) {
  m_settings->keyboard_enabled = enabled;
  if (!m_settings->keyboard_enabled) {
    // Reset inputs as this device won't be able to be read from again!
    const std::lock_guard<std::mutex> lock(m_pad_mutex);
    clear_inputs_locked();
  }
}

void InputManager::enqueue_update_mouse_options(const bool enabled,
                                                const bool control_camera,
                                                const bool control_movement) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push(
      {EEInputEventType::UPDATE_MOUSE_OPTIONS, enabled, control_camera, control_movement, {}});
}

void InputManager::update_mouse_options(const bool enabled,
                                        const bool control_camera,
                                        const bool control_movement) {
  m_mouse_enabled = enabled;
  // The game thread takes the camera movement that these calls reset.
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  if (!m_mouse_enabled) {
    // Reset inputs as this device won't be able to be read from again!
    clear_inputs_locked();
  }
  // Switch relevant flags over related to the mouse
  m_mouse.enable_camera_control(enabled && control_camera);
  if (m_menu_active) {
    m_mouse.enable_relative_mode(false);
  }
  m_mouse.enable_movement_control(enabled && control_movement);
}

void InputManager::set_wait_for_bind(const InputDeviceType device_type,
                                     const bool for_analog,
                                     const bool for_minimum_analog,
                                     const int input_idx) {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  m_waiting_for_bind = InputBindAssignmentMeta();
  m_waiting_for_bind->device_type = device_type;
  m_waiting_for_bind->pad_idx = input_idx;
  m_waiting_for_bind->for_analog = for_analog;
  m_waiting_for_bind->for_analog_minimum = for_minimum_analog;
  m_waiting_for_bind->seen_keyboard_confirm_up = false;
  m_waiting_for_bind->keyboard_confirmation_binds =
      m_settings->keyboard_binds.lookup_button_binds(PadData::CROSS);
  m_waiting_for_bind->seen_controller_confirm_neutral = false;
  if (m_controller_port_mapping.find(0) != m_controller_port_mapping.end() &&
      m_controller_port_mapping.at(0) < (int)m_available_controllers.size() &&
      m_settings->controller_binds.find(
          m_available_controllers.at(m_controller_port_mapping.at(0))->get_guid()) !=
          m_settings->controller_binds.end()) {
    m_waiting_for_bind->controller_confirmation_binds =
        m_settings->controller_binds
            .at(m_available_controllers.at(m_controller_port_mapping.at(0))->get_guid())
            .lookup_button_binds(PadData::CROSS);
  }
  if (g_game_version != GameVersion::JakX) {
    auto keyboard_circle_binds = m_settings->keyboard_binds.lookup_button_binds(PadData::CIRCLE);
    m_waiting_for_bind->keyboard_confirmation_binds.insert(
        m_waiting_for_bind->keyboard_confirmation_binds.end(), keyboard_circle_binds.begin(),
        keyboard_circle_binds.end());
    // Enter confirms in menus whatever it is bound to, so letting go of it must not bind it.
    for (const u32 key : {SDLK_RETURN, SDLK_KP_ENTER}) {
      m_waiting_for_bind->keyboard_confirmation_binds.push_back(
          InputBindingInfo(InputBinding(g_game_version == GameVersion::Jak1 ? PadData::CIRCLE
                                                                            : PadData::CROSS),
                           InputDeviceType::KEYBOARD, key, false));
    }
    if (m_controller_port_mapping.find(0) != m_controller_port_mapping.end() &&
        m_controller_port_mapping.at(0) < (int)m_available_controllers.size() &&
        m_settings->controller_binds.find(
            m_available_controllers.at(m_controller_port_mapping.at(0))->get_guid()) !=
            m_settings->controller_binds.end()) {
      auto controller_circle_binds =
          m_settings->controller_binds
              .at(m_available_controllers.at(m_controller_port_mapping.at(0))->get_guid())
              .lookup_button_binds(PadData::CIRCLE);
      m_waiting_for_bind->controller_confirmation_binds.insert(
          m_waiting_for_bind->controller_confirmation_binds.end(), controller_circle_binds.begin(),
          controller_circle_binds.end());
    }
  }
}

void InputManager::set_camera_sens(const float xsens, const float ysens) {
  m_mouse.set_camera_sens(xsens, ysens);
}

void InputManager::reset_input_bindings_to_defaults(const int port,
                                                    const InputDeviceType device_type) {
  const std::lock_guard<std::mutex> lock(m_pad_mutex);
  switch (device_type) {
    case InputDeviceType::CONTROLLER:
      if (m_controller_port_mapping.find(port) != m_controller_port_mapping.end() &&
          m_controller_port_mapping.at(port) < (int)m_available_controllers.size() &&
          m_settings->controller_binds.find(
              m_available_controllers.at(m_controller_port_mapping.at(port))->get_guid()) !=
              m_settings->controller_binds.end()) {
        m_settings->controller_binds
            .at(m_available_controllers.at(m_controller_port_mapping.at(port))->get_guid())
            .set_bindings(DEFAULT_CONTROLLER_BINDS);
      }
      break;
    case InputDeviceType::KEYBOARD:
      m_settings->keyboard_binds.set_bindings(DEFAULT_KEYBOARD_BINDS);
      break;
    case InputDeviceType::MOUSE:
      m_settings->mouse_binds.set_bindings(
          (g_game_version == GameVersion::Jak2 || g_game_version == GameVersion::Jak3)
              ? JAK2_MOUSE_BINDS
              : DEFAULT_MOUSE_BINDS);
      break;
  }
}

void InputManager::enqueue_set_auto_hide_mouse(const bool auto_hide_mouse) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({EEInputEventType::SET_AUTO_HIDE_MOUSE, auto_hide_mouse, {}, {}, {}});
}

void InputManager::enqueue_controller_clear_trigger_effect(
    const int port,
    const dualsense_effects::TriggerEffectOption option) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({.type = EEInputEventType::CONTROLLER_CLEAR_TRIGGER_EFFECT,
                       .param1 = port,
                       .param2 = option});
}

void InputManager::enqueue_controller_send_trigger_effect_feedback(
    const int port,
    const dualsense_effects::TriggerEffectOption option,
    const u8 position,
    const u8 strength) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({.type = EEInputEventType::CONTROLLER_SEND_TRIGGER_EFFECT_FEEDBACK,
                       .param1 = port,
                       .param2 = option,
                       .param3 = position,
                       .param4 = strength});
}

void InputManager::enqueue_controller_send_trigger_effect_vibrate(
    const int port,
    const dualsense_effects::TriggerEffectOption option,
    const u8 position,
    const u8 amplitude,
    const u8 frequency) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({.type = EEInputEventType::CONTROLLER_SEND_TRIGGER_EFFECT_VIBRATE,
                       .param1 = port,
                       .param2 = option,
                       .param3 = position,
                       .param4 = amplitude,
                       .param5 = frequency});
}

void InputManager::enqueue_controller_send_trigger_effect_weapon(
    const int port,
    const dualsense_effects::TriggerEffectOption option,
    const u8 start_position,
    const u8 end_position,
    const u8 strength) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({.type = EEInputEventType::CONTROLLER_SEND_TRIGGER_EFFECT_WEAPON,
                       .param1 = port,
                       .param2 = option,
                       .param3 = start_position,
                       .param4 = end_position,
                       .param5 = strength});
}

void InputManager::enqueue_controller_send_trigger_rumble(const int port,
                                                          const u16 left_rumble,
                                                          const u16 right_rumble,
                                                          const u32 duration_ms) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({.type = EEInputEventType::CONTROLLER_SEND_TRIGGER_RUMBLE,
                       .param1 = port,
                       .param2 = left_rumble,
                       .param3 = right_rumble,
                       .param4 = duration_ms});
}

void InputManager::enqueue_set_trigger_effects_enabled(const bool enabled) {
  const std::lock_guard<std::mutex> lock(m_event_queue_mtx);
  ee_event_queue.push({.type = EEInputEventType::SET_TRIGGER_EFFECTS_ENABLED, .param1 = enabled});
}

void InputManager::set_auto_hide_mouse(const bool auto_hide_mouse) {
  m_auto_hide_mouse = auto_hide_mouse;
  if (!auto_hide_mouse) {
    hide_cursor(false);
  }
}

void InputManager::clear_inputs_locked() {
  // Reset inputs as this device won't be able to be read from again!
  // Forget held keys first. Letting go of one after its stick was centered would push the stick
  // the other way, for good.
  if (m_data.find(m_keyboard_and_mouse_port) != m_data.end()) {
    m_keyboard.clear_actions(m_data.at(m_keyboard_and_mouse_port));
  }
  for (auto& [port, data] : m_data) {
    data->clear();
  }
}
