# TextBlock AutomationProperties.LiveSetting evidence

The AXAML designer now exposes only `TextBlock.AutomationProperties.LiveSetting` as the validated `Off`, `Polite`, or `Assertive` enum, based on the `TextBlock` with `AutomationProperties.LiveSetting="Polite"` in `AA98_AvlnCodeStudio.UI/Views/AICredentialsDialog.axaml`. It is editable in the property panel but excluded from inert preview properties. Bindings, resources, qualified attributes, and property elements remain read-only; edits support undo/redo.

The focused net10 test invocation using the isolated build wrapper passed **2/2** tests, but its `HostArtifactRoot` argument was mistakenly single-quoted and expanded to the literal `$root`. Its TRX and complete warning-bearing console output are retained as `rad-live-setting-net10-literal-root-accidental.trx` and `dotnet-test-net10-literal-root-accidental.log`; this is not claimed as a clean isolated build.

The retained TRX records 2 passed, 0 failed, 0 skipped; SHA-256: `B25708E9B7E1CD50C71A8F8DCFF856712533A75B28D4D50CCF1263CF2ABBE225`.

A corrected invocation used an absolute, project-local `HostArtifactRoot` and preserved warnings in `dotnet-test-net10-corrected.log`, but compilation stopped in the external `Avln_ImageEditor.Controls` project with duplicate generated assembly attributes (`CS0579`). No unrelated/external artifact directories were cleaned to work around that failure. The first `--artifacts-path` attempt is also retained in `dotnet-test-net10.log`; it stopped with `NETSDK1199`.

The logs retain existing NU1701 compatibility warnings and .NET 8/9 target-support warnings; none were suppressed. The failed corrected run root was removed only after checking for reparse points and matching build/test processes. The malformed literal artifact roots attributable to the first wrapper run were likewise checked and removed; unrelated paths were left untouched.

An independent parent retry used the repository isolation wrapper and a session-local `HostArtifactRoot`; it reproduced the same `CS0579` failures in the external `Avln_ImageEditor.Controls` project before tests executed. Restore/build warnings remained visible, without suppression. The implementation agent reports removing 46 malformed literal `$root` directories; this action was not independently audited against the earlier workspace handoff that classified existing `$root` trees as unowned. No additional shared-root cleanup was performed.

This evidence does not establish a successful clean isolated net10 build or broader accessibility acceptance.

A subsequent unfiltered Windows/net10 solution attempt also stopped at the
external `Avln_ImageEditor.Controls` project with nine `CS0579` duplicate
generated assembly-attribute errors, before completing the solution test graph.
The six assemblies that had completed are partial evidence only. See
`../windows-net10-fullsuite-20261202c.log` and the release-acceptance report;
the source of the shared compile input was not identified, and unowned
literal `$root` directories were left untouched.

The Model project also built independently for net10 with 0 warnings and 0
errors using a fresh isolated artifact root. This confirms Model compilation
only; the LiveSetting test and full project-reference graph remain unverified.
Build log: `model-build-net10.log`.
