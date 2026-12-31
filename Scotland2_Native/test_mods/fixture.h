#pragma once
#include <stddef.h>

#include "scotland2/modloader.h"

#ifdef _WIN32
#define FIXTURE_EXPORT __declspec(dllexport)
#else
#define FIXTURE_EXPORT __attribute__((visibility("default")))
#endif
