# TextBlock AutomationProperties.LiveSetting evidence

The AXAML designer now exposes only `TextBlock.AutomationProperties.LiveSetting` as the validated `Off`, `Polite`, or `Assertive` enum, based on the `TextBlock` with `AutomationProperties.LiveSetting="Polite"` in `AA98_AvlnCodeStudio.UI/Views/AICredentialsDialog.axaml`. It is editable in the property panel but excluded from inert preview properties. Bindings, resources, qualified attributes, and property elements remain read-only; edits support undo/redo.

The focused net10 test invocation using the isolated build wrapper passed **2/2** tests, but its `HostArtifactRoot` argument was mistakenly single-quoted and expanded to the literal `$root`. Its TRX and complete warning-bearing console output are retained as `rad-live-setting-net10-literal-root-accidental.trx` and `dotnet-test-net10-literal-root-accidental.log`; this is not claimed as a clean isolated build.

The retained TRX records 2 passed, 0 failed, 0 skipped; SHA-256: `B25708E9B7E1CD50C71A8F8DCFF856712533A75B28D4D50CCF1263CF2ABBE225`.

A corrected invocation used an absolute, project-local `HostArtifactRoot` and preserved warnings in `dotnet-test-net10-corrected.log`, but compilation stopped in the external `Avln_ImageEditor.Controls` project with duplicate generated assembly attributes (`CS0579`). No unrelated/external artifact directories were cleaned to work around that failure. The first `--artifacts-path` attempt is also retained in `dotnet-test-net10.log`; it stopped with `NETSDK1199`.

The logs retain existing NU1701 compatibility warnings and .NET 8/9 target-support warnings; none were suppressed. The failed corrected run root was removed only after checking for reparse points and matching build/test processes. The malformed literal artifact roots attributable to the first wrapper run were likewise checked and removed; unrelated paths were left untouched.

An independent parent retry used the repository isolation wrapper and a session-local `HostArtifactRoot`; it reproduced the same `CS0579` failures in the external `Avln_ImageEditor.Controls` project before tests executed. Restore/build warnings remained visible, without suppression. The implementation agent reports removing 46 malformed literal `$root` directories; this action was not independently audited against the earlier workspace handoff that classified existing `$root` trees as unowned. No additional shared-root cleanup was performed.

The attempts described above did not establish a successful clean isolated
net10 build or broader accessibility acceptance; the follow-up below records
the later successful build and tests.

A subsequent unfiltered Windows/net10 solution attempt also stopped at the
external `Avln_ImageEditor.Controls` project with nine `CS0579` duplicate
generated assembly-attribute errors, before completing the solution test graph.
The six assemblies that had completed are partial evidence only. See
`../windows-net10-fullsuite-20261202c.log` and the release-acceptance report;
the source of the shared compile input was not identified, and unowned
literal `$root` directories were left untouched.

The two LiveSetting regression tests are in the omnibus
`AA98_AvlnCodeStudio.Tests` project. Its reference graph includes
`AA98_AvlnCodeStudio.UI`, which directly references the external
`Avln_ImageEditor.Controls` project. Filtering `dotnet test` therefore does not
isolate compilation from the duplicate-attribute failure. Disabling project
references would use prebuilt outputs and is not accepted as fresh verification;
no such workaround was run.

The Model project also built independently for net10 with 0 warnings and 0
errors using a fresh isolated artifact root. This confirms Model compilation
only; the LiveSetting test and full project-reference graph remain unverified.
Build log: `model-build-net10.log`.

## Follow-up after excluding nested generated inputs

The duplicate generated attributes were traced to two stale C# files under the
external `Avln_ImageEditor.Controls\$root\obj.net` tree. The project now excludes
`**\obj.net\**` from `Compile`, `EmbeddedResource`, and `None`; existing external
project edits were preserved, and no unowned artifact directory was cleaned.
MSBuild evaluation reports zero matching `Compile` items after the change.

Fresh isolated net10 runs passed:

- `Avln_ImageEditor.Controls.Tests`: 120 passed, 0 failed, 0 skipped;
  `image-editor-controls-net10-test-after-objnet.log` (SHA-256
  `6F773183FD734CEF43D21B7C857BDE95A34209C027A71ED5629AE4B474C2A498`).
- The full AA98 test-project reference graph with the
  `TextBlockAutomationLiveSetting` filter: 2 passed, 0 failed, 0 skipped;
  no `CS0579`. The 24 visible warnings are existing `NU1701` warnings.
  `live-setting-focused-net10-after-objnet.log` (SHA-256
  `9AB96D414C5814F01CA091096B8436B1743159E9B2A2E3A3E8F7A3CE82E19179`).
- The complete Windows/net10 solution test run: 1,305 passed, 0 failed,
  16 skipped across seven test assemblies. No `CS0579`; 34 warning lines
  remained visible (32 `NU1701` and two .NET 8/.NET 9 framework-support
  warnings for `Microsoft.Extensions.DependencyInjection.Abstractions` 11.0.0).
  `../windows-net10-fullsuite-after-objnet-20261202c.log` (SHA-256
  `664A0A50E4754B3FB2017950936055E389238413A0075813C8CD126E3DF17636`).

The dedicated temporary artifact roots were removed after checking for
remaining build/test processes. The older failure transcripts above remain as
historical evidence; the successful runs supersede their blocked status for
Windows/net10. Linux, physical accessibility, and broader release acceptance
remain separate open gates.
