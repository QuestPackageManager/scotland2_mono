// Hooks the C# methods in Tests/MonoHookTests.cs.
#include "../src/mono_hook.h"
#include "fixture.h"

typedef struct {
  float x, y, z;
} Vector3;

// By the number that fixture_install gets.
static int32_t ids[4];
static void* originals[4];

typedef int32_t (*Add)(int32_t a, int32_t b);
typedef Vector3 (*Move)(void* this, Vector3 by, float factor);
typedef void* (*Describe)(void* value, uint8_t flag, uint16_t letter);
typedef int32_t (*Twice)(int32_t a);

static int32_t add_hook(int32_t a, int32_t b) { return ((Add)originals[0])(a, b) + 1000; }

// Structs are where Mono's calling convention differs from C.
static Vector3 move_hook(void* this, Vector3 by, float factor) {
  Vector3 result = ((Move)originals[1])(this, by, factor);
  result.x += 100;
  return result;
}

// Turns an exception into null, and returns other results as they are.
static void* describe_hook(void* value, uint8_t flag, uint16_t letter) {
  void* result = ((Describe)originals[2])(value, flag, letter);
  return modloader_mono_hook_take_exception() != NULL ? NULL : result;
}

static int32_t twice_hook(int32_t a) { return ((Twice)originals[3])(a) * 2; }

FIXTURE_EXPORT int fixture_install(void* method, int hook, char const** error) {
  void* hooks[] = { (void*)add_hook, (void*)move_hook, (void*)describe_hook, (void*)twice_hook };
  return (int)modloader_mono_hook_install(method, hooks[hook], &ids[hook], &originals[hook], error);
}

FIXTURE_EXPORT int fixture_uninstall(int hook) { return modloader_mono_hook_uninstall(ids[hook]); }

FIXTURE_EXPORT int fixture_add_original(int a, int b) { return add_hook(a, b) - 1000; }

// Has the original of describe throw for null, and leaves the exception there.
FIXTURE_EXPORT void* fixture_describe_null(void) { return ((Describe)originals[2])(NULL, 0, 'x'); }

FIXTURE_EXPORT void* fixture_take_exception(void) { return modloader_mono_hook_take_exception(); }
