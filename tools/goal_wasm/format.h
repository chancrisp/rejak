#pragma once

// Freestanding subset of GOAL's format for the wasm32 feasibility build. No libc, no imports.
// Supports ~D ~f ~16X ~8x ~X ~A ~T ~% ~~. Anything else traps. As in the native kernel, unused trailing
// arguments are ignored. Included by a single translation unit.

#include <stdint.h>

static char output[16384];  // always NUL-terminated at output[output_len]
static uint32_t output_len;

static void goal_format_put(char c) {
  if (output_len >= sizeof(output) - 1) {
    __builtin_trap();
  }
  output[output_len++] = c;
  output[output_len] = 0;
}

static void goal_format_integer(uint64_t value, unsigned base, unsigned min_digits) {
  char digits[20];  // UINT64_MAX in base 10
  unsigned count = 0;
  do {
    digits[count++] = "0123456789abcdef"[value % base];
    value /= base;
  } while (value || count < min_digits);
  while (count) {
    goal_format_put(digits[--count]);
  }
}

// Follows cvt_float/ftoa in game/kernel/common/kprint.cpp: single precision math, and digits past
// the fourth decimal are truncated, not rounded. NaN and infinities both print as NaN.
static void goal_format_float(uint32_t bits) {
  union {
    uint32_t bits;
    float value;
  } in = {bits};
  if ((bits & 0x7f800000) == 0x7f800000) {
    goal_format_put('N');
    goal_format_put('a');
    goal_format_put('N');
    return;
  }

  float x = in.value;
  if (x < 0.f) {  // false for -0.0, which prints without a sign
    goal_format_put('-');
    x = -x;
  }

  float integer = __builtin_truncf(x);
  float fraction = x - integer;
  char digits[40];  // FLT_MAX has 39 integer digits
  unsigned count = 0;
  do {
    float quotient = integer / 10.f;
    integer = __builtin_truncf(quotient);
    digits[count++] = (char)('0' + (int)((quotient - integer) * 10.f + 0.5f));
  } while (integer != 0.f && count < sizeof(digits));
  while (count) {
    goal_format_put(digits[--count]);
  }

  goal_format_put('.');
  for (int i = 0; i < 4; i++) {
    fraction *= 10.f;
    float digit = __builtin_truncf(fraction);
    goal_format_put((char)('0' + (int)digit));
    fraction -= digit;
  }
}

static uint64_t goal_format_arg(const uint64_t* args, unsigned count, unsigned* next) {
  if (*next >= count) {
    __builtin_trap();
  }
  return args[(*next)++];
}

// Appends to output. A trap may leave the text before the failing directive in place.
static void goal_format(const char* fmt, const uint64_t* args, unsigned count) {
  if (!fmt || (!args && count)) {
    __builtin_trap();
  }
  unsigned next = 0;
  while (*fmt) {
    char c = *fmt++;
    if (c != '~') {
      goal_format_put(c);
      continue;
    }

    switch (*fmt++) {
      case '%':
        goal_format_put('\n');
        break;
      case '~':
        goal_format_put('~');
        break;
      case 'T':
        goal_format_put('\t');
        break;
      case 'X':
        goal_format_integer(goal_format_arg(args, count, &next), 16, 0);
        break;
      case '8':
        if (*fmt++ != 'x') {
          __builtin_trap();
        }
        goal_format_integer(goal_format_arg(args, count, &next), 16, 8);
        break;
      case 'D': {
        uint64_t value = goal_format_arg(args, count, &next);
        if (value >> 63) {
          goal_format_put('-');
          value = 0 - value;  // unsigned, so INT64_MIN is fine
        }
        goal_format_integer(value, 10, 1);
        break;
      }
      case 'f':
        goal_format_float((uint32_t)goal_format_arg(args, count, &next));
        break;
      case '1':
        if (fmt[0] != '6' || fmt[1] != 'X') {
          __builtin_trap();
        }
        fmt += 2;
        goal_format_integer(goal_format_arg(args, count, &next), 16, 16);
        break;
      case 'A': {
        uint64_t address = goal_format_arg(args, count, &next);
        if (!address || address > UINT32_MAX) {
          __builtin_trap();
        }
#ifdef GOAL_FORMAT_NAME
        const char* name = GOAL_FORMAT_NAME((uint32_t)address);
#else
        const char* name = (const char*)(uintptr_t)address;
#endif
        for (const char* s = name; *s; s++) {
          goal_format_put(*s);
        }
        break;
      }
      default:  // includes a trailing ~
        __builtin_trap();
    }
  }
}
