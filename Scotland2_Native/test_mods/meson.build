fixture_args = {
  'dependencies': scotland2,
  'gnu_symbol_visibility': 'hidden',
  'link_args': link_args,
  'name_prefix': '',
}

basic = shared_library('basic', 'basic.c', kwargs: fixture_args)
z_dependency = shared_library('z_dependency', 'z_dependency.c', kwargs: fixture_args)
shared_library('no_entry_points', 'no_entry_points.c', kwargs: fixture_args)
shared_library('null_info', 'null_info.c', kwargs: fixture_args)
shared_library('a_dependent', 'a_dependent.c', link_with: z_dependency, kwargs: fixture_args)
shared_library('inherits_entry_points', 'inherits_entry_points.c', link_with: basic, kwargs: fixture_args)
shared_library('mono_hooks', 'mono_hooks.c', link_with: sl2, kwargs: fixture_args)
shared_library('api_user', 'api_user.c', link_with: sl2, kwargs: fixture_args)
