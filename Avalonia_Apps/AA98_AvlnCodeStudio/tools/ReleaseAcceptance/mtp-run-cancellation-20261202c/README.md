# MTP selected-case cancellation regression

The MTP test service now has a focused cancellation regression asserting that
the selected opaque UID is preserved, cancellation reaches the run request,
graceful exit is skipped after cancellation, and client shutdown still occurs.
The Testing component README documents the behavior; no product service change
was made and VSTest remains the default.

The retained TRX reports **17/17 passed** and includes the new test name:
`MtpServerModeTestServiceTests-net10-reported.trx` (SHA-256
`5449845B6662BDCBBF597524F7DF32ED4BA65C8CD1D794CCC3F8C9E366BB0557`). It was
produced with `--no-build --no-restore`. The loaded binary's provenance relative
to the changed source could not be established. Fresh builds were blocked by
duplicate generated assembly attributes from concurrently present, unowned
literal `$root` directories; those directories were not modified. Therefore
this TRX is reported test evidence, not a verified build of the current source
snapshot.

The todo remains open for MTP full-project execution/debugging, external
adapters, and simultaneous multi-process debugging.
