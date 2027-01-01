// Hooks the C# methods in Tests/MonoHookTests.cs.
#include "../src/mono_hook.h"
#include "fixture.h"

typedef struct {
  float x, y, z;
} Vector3;

// By the number that fixture_install gets.
static int32_t ids[4];

static int32_t add_hook(int32_t a, int32_t b) {
  void* args[] = { &a, &b };
  int32_t result = 0;
  modloader_mono_hook_call_original(ids[0], args, &result);
  return result + 1000;
}

// Structs are where Mono's calling convention differs from C.
static Vector3 move_hook(void* this, Vector3 by, float factor) {
  void* args[] = { &this, &by, &factor };
  Vector3 result = { 0 };
  modloader_mono_hook_call_original(ids[1], args, &result);
  result.x += 100;
  return result;
}

// Turns an exception into null, and returns other results as they are.
static void* describe_hook(void* value, uint8_t flag, uint16_t letter) {
  void* args[] = { &value, &flag, &letter };
  void* result = NULL;
  void* exception = modloader_mono_hook_call_original(ids[2], args, &result);
  return exception != NULL ? NULL : result;
}

static int32_t twice_hook(int32_t a) {
  void* args[] = { &a };
  int32_t result = 0;
  modloader_mono_hook_call_original(ids[3], args, &result);
  return result * 2;
}

FIXTURE_EXPORT int fixture_install(void* method, int hook, char const** error) {
  void* hooks[] = { (void*)add_hook, (void*)move_hook, (void*)describe_hook, (void*)twice_hook };
  return (int)modloader_mono_hook_install(method, hooks[hook], &ids[hook], error);
}

FIXTURE_EXPORT int fixture_uninstall(int hook) { return modloader_mono_hook_uninstall(ids[hook]); }

FIXTURE_EXPORT int fixture_add_original(int a, int b) { return add_hook(a, b) - 1000; }

// The exception that the original of describe throws for null.
FIXTURE_EXPORT void* fixture_describe_exception(void) {
  void* value = NULL;
  uint8_t flag = 0;
  uint16_t letter = 'x';
  void* args[] = { &value, &flag, &letter };
  void* result = NULL;
  return modloader_mono_hook_call_original(ids[2], args, &result);
}
