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
not all legal Windows filenames. The root integration test also creates roots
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

Verified with .NET 10 and Git 2.43.0 on Windows and Git 2.53.0 on Linux
(WSL workspace filesystem): all 14 Git/Workspace tests passed, including both
real-repository tests. The Linux run used a focused test graph linking the
same test and workspace-selection sources; the Windows run used the existing
test project with previously built unrelated references. Targeted whitespace
format verification passed. Existing dependency/platform warnings remain.
