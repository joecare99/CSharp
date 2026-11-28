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
losslessly by this string-based contract. Repository-root discovery remains
line-oriented. No Git operation here stages, commits, or contacts a remote.

`GitStatusPathIntegrationTests` creates a disposable repository with local
identity and settings, compares the real Git `-z` output and adapter results,
and removes it afterward. It exercises spaces, non-ASCII, a staged rename with
an unstaged edit, modified, untracked and ignored paths. Linux additionally
tests quote, backslash, newline and ` -> ` characters; these characters are
not all legal Windows filenames. The tests require Git on PATH and a writable
workspace filesystem supporting the tested names. `GitVersionControlServiceTests`,
`GitCommandRunnerTests` and `WorkspaceVersionControlServiceTests` cover the
mapping, process lifecycle and adapter selection separately.
