project(
  'scotland2_desktop',
  'c',
  version: '0.1.0',
  meson_version: '>=1.1.0',
  default_options: ['c_std=gnu11', 'warning_level=2', 'werror=true', 'buildtype=release'],
)

cc = meson.get_compiler('c')
if cc.get_id() == 'msvc'
  error('scotland2/modloader.h needs clang or MinGW GCC, not MSVC')
endif

if not import('fs').is_file('extern/includes/scotland2/modloader.h')
  error('scotland2/modloader.h not found. Run "qpm2 restore" in ' + meson.current_source_dir() + ' first.')
endif
scotland2 = declare_dependency(include_directories: include_directories('extern/includes'))

link_args = []
if host_machine.system() == 'windows'
  # Do not depend on MinGW runtime DLLs that players do not have.
  link_args += cc.get_supported_link_arguments('-static-libgcc')
elif host_machine.system() == 'darwin'
  # Games run as arm64 on Apple Silicon if they can, otherwise as x64 under Rosetta.
  universal = ['-arch', 'x86_64', '-arch', 'arm64']
  add_project_arguments(universal, language: 'c')
  add_project_link_arguments(universal, language: 'c')
endif

sl2 = shared_library(
  'sl2',
  'src/sl2.c',
  dependencies: scotland2,
  gnu_symbol_visibility: 'hidden',
  link_args: link_args,
  # Always sl2.dll, which mods link to by name. Never libsl2.dll.
  name_prefix: host_machine.system() == 'windows' ? '' : 'lib',
  vs_module_defs: 'src/sl2.def',
)

if get_option('test_mods')
  subdir('test_mods')
endif
