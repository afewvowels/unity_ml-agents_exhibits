// Stand-ins for App UI's TextMate syntax highlighter (com.unity.dt.app-ui, pulled in by the
// Inference Engine). Its native web library, libAppUITextMateLib.a, was compiled with an older
// Emscripten and won't link on Unity 6.6 (undefined symbol _emval_take_value), so
// Editor/WebBuildFixes.cs leaves it out of web builds and these empty functions take its place.
// Nothing in the exhibits highlights code, so they're never called; they just let the link finish.
// If the real library is ever linked again, its definitions win and these are ignored.
mergeInto(LibraryManager.library, {
  textmate_get_initial_state: function () { return 0; },
  textmate_grammar_get_scope_name: function () { return 0; },
  textmate_oniglib_create: function () { return 0; },
  textmate_registry_create: function () { return 0; },
  textmate_registry_get_color_map: function () { return 0; },
  textmate_registry_load_grammar: function () { return 0; },
  textmate_theme_load_from_file: function () { return 0; },
  textmate_theme_load_from_json: function () { return 0; },
  textmate_tokenize_line: function () { return 0; },
  textmate_tokenize_line2: function () { return 0; },
  textmate_tokenize_line2_utf16: function () { return 0; },
  textmate_tokenize_line_utf16: function () { return 0; },
  textmate_tokenize_lines2_utf16: function () { return 0; },
  textmate_tokenize_lines_utf16: function () { return 0; },
  textmate_registry_add_grammar_from_file: function () { return 0; },
  textmate_registry_add_grammar_from_json: function () { return 0; },
  textmate_registry_set_theme: function () { return 0; },
  textmate_theme_get_font_style: function () { return 0; },
  textmate_theme_get_background: function () { return 0; },
  textmate_theme_get_default_background: function () { return 0; },
  textmate_theme_get_default_foreground: function () { return 0; },
  textmate_theme_get_foreground: function () { return 0; },
  textmate_free_color_map: function () { return 0; },
  textmate_free_tokenize_lines_result: function () { return 0; },
  textmate_free_tokenize_lines_result2: function () { return 0; },
  textmate_free_tokenize_result: function () { return 0; },
  textmate_free_tokenize_result2: function () { return 0; },
  textmate_oniglib_dispose: function () { return 0; },
  textmate_registry_dispose: function () { return 0; },
  textmate_theme_dispose: function () { return 0; }
});
