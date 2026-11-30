# AXAML Designer preview

The inert AXAML preview renders supported literal markup without executing bindings or converters.

For `Image` controls, only literal `avares://<assembly>/Assets/...` URIs and project asset paths beginning with `/Assets/` are loaded as static Avalonia bitmaps. Other URI schemes, relative paths outside `/Assets/`, and paths containing traversal segments are rejected. Project asset paths resolve against already loaded assemblies; use an explicit `avares://` URI to disambiguate. Missing or invalid assets, HTTP(S)/file sources, bindings, static resources, and dynamic resources remain read-only fallbacks and are shown as unavailable rather than evaluated.
