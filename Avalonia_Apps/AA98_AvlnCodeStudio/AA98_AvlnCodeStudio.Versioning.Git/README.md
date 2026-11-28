# Git versioning

The adapter discovers the repository root and branch locally and reads
`git status --porcelain=v1 -z --ignored`. Paths in `Changes` are Git's
repository-relative paths, with `/` separators; they are not absolute or
UI-escaped. For a rename or copy, `Path` is the destination and
`PreviousPath` is the source (Git's `-z` wire order is destination, source).
Whitespace, Unicode, quotes, backslashes and newlines are retained when the
filesystem and UTF-8 representation allow them.

`IsStaged` reflects the index column; `ChangeKind` is the existing combined
summary, prioritizing rename, copy, add, delete, then modification. For
example, `RM` is a staged rename even with an unstaged modification.
Untracked files are added but not staged; ignored entries are unknown and
ignored. `HasLocalChanges` excludes ignored entries. Git may collapse
untracked or ignored directories according to its status defaults.

When change enumeration is requested and repository discovery succeeds, a
nonzero status exit or malformed NUL-delimited output raises
`VersionControlStatusException` rather than returning a clean snapshot. This
includes incomplete rename/copy pairs, missing terminators, empty records and
unknown status codes. The message does not include Git stderr or paths, which
may contain secrets. Cancellation remains cancellation. An empty successful
output is a valid clean status. The workbench keeps the workspace available,
shows the status error, and clears it on a later successful inspection or
provider change; obsolete results do not replace a newer workspace.

The protocol cannot detect truncation exactly at a complete record boundary,
or a client that incorrectly returns success with empty output. In particular,
if a rename/copy source is missing and the next NUL-terminated record is
mistakenly consumed as that source, the bytes are indistinguishable from a
valid source filename that happens to look like a status record. Similarly, a
source truncated to another nonempty NUL-terminated filename cannot be
detected. A missing source at the end of the output, an empty source or a
missing final terminator is rejected.
Repository discovery and branch failures retain their existing behavior;
requests with `IncludeChanges = false` intentionally do not inspect local changes.

The public legacy `ParseChanges` method accepts the original line-oriented
porcelain format for compatibility, but does not decode Git's quoted paths;
the live adapter uses the NUL-delimited parser instead. Git stdout is decoded
as UTF-8; arbitrary non-UTF-8 filename bytes on Unix cannot be represented
losslessly by this string-based contract, including repository roots. Root
discovery uses `git rev-parse --show-toplevel` and removes exactly its final LF,
not whitespace or Git quoting. This assumes a Git client emitting the unquoted
root followed by LF and UTF-8 output (including on Windows); a wrapper that
changes this protocol is not supported. An embedded or final newline, CR,
space, quote or backslash is otherwise part of the root. No adapter operation
here stages, commits, or contacts a remote. The returned root is Git's path;
on Windows Git can resolve a substituted drive or junction to a physical path.

`GitStatusPathIntegrationTests` creates a disposable repository with local
identity and settings, compares the real Git `-z` output and adapter results,
and removes it afterward. It exercises spaces, non-ASCII, a staged rename with
an unstaged edit, modified, untracked and ignored paths. Linux additionally
tests quote, backslash, newline and ` -> ` characters; these characters are
not all legal Windows filenames. It also checks a rename source named
`M  source.txt`, which resembles an entire status record; fake-runner tests
cover the same ambiguity for both renames and copies and incomplete sources.
The root integration test also creates roots
and nested request paths containing spaces and non-ASCII; on Linux it checks
leading/trailing spaces, newline, CR, quotes and backslash, including a final
newline in a root. It checks root, branch, modified path, and propagation of a
nonexistent request directory. Unsupported Unix directory names are reported
as inconclusive. The tests require Git on PATH and a writable workspace
filesystem supporting the tested names. Fixture setup uses local Git config;
for isolated runs disable system/global Git configuration in the test process.
`GitVersionControlServiceTests`,
`GitCommandRunnerTests` and `WorkspaceVersionControlServiceTests` cover the
mapping, process lifecycle and adapter selection separately.
The status tests also inject command failures, malformed and truncated records,
conflicts, copy records and cancellation. The real-repository path test corrupts
only its disposable repository's index to exercise an actual Git status failure.
Workbench regressions check the displayed error, editor usability, recovery,
provider changes, cancellation and an obsolete failure arriving after a newer
workspace has opened.

Verified with .NET 10 and Git 2.43.0 on Windows and Git 2.53.0 on Linux
(WSL workspace filesystem): 46 focused Git, workspace and workbench tests
passed on each platform using separately isolated test-project build graphs.
Targeted whitespace format verification passed. Existing dependency and
platform/nullability warnings in unrelated projects remain.
