using AA98_AvlnCodeStudio.Model.Workspaces;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AA98_AvlnCodeStudio.Tests.Engineering;

[TestClass]
public sealed class WorkspaceFileChangeServiceTests
{
    [TestMethod]
    public void PrepareAndApply_RequireConfirmationAndPreserveOriginalSnapshot()
    {
        WithTemporaryDirectory(root =>
        {
            string existingPath = Path.Combine(root, "View.axaml");
            File.WriteAllText(existingPath, "<TextBlock Text=\"Before\" />");
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.ReplaceExisting(
                        "View.axaml",
                        "<TextBlock Text=\"Before\" />",
                        "<TextBlock Text=\"After\" />"),
                    WorkspaceFileChangeRequest.CreateNew("ViewModel.cs", "partial class ViewModel { }"),
                ]);

            Assert.AreEqual(2, proposal.Changes.Count);
            Assert.AreEqual("<TextBlock Text=\"Before\" />", proposal.Changes[0].OriginalContent);
            Assert.IsFalse(proposal.Changes[0].IsNewFile);
            Assert.IsTrue(proposal.Changes[1].IsNewFile);
            Assert.AreEqual("<TextBlock Text=\"Before\" />", File.ReadAllText(existingPath));
            Assert.IsFalse(File.Exists(Path.Combine(root, "ViewModel.cs")));
            Assert.ThrowsExactly<InvalidOperationException>(() => service.Apply(proposal, confirmed: false));
            Assert.AreEqual("<TextBlock Text=\"Before\" />", File.ReadAllText(existingPath));

            service.Apply(proposal, confirmed: true);

            Assert.AreEqual("<TextBlock Text=\"After\" />", File.ReadAllText(existingPath));
            Assert.AreEqual("partial class ViewModel { }", File.ReadAllText(Path.Combine(root, "ViewModel.cs")));
        });
    }

    [TestMethod]
    public void Apply_RejectsStaleProposalBeforeChangingAnyTarget()
    {
        WithTemporaryDirectory(root =>
        {
            string existingPath = Path.Combine(root, "View.axaml");
            string newPath = Path.Combine(root, "ViewModel.cs");
            File.WriteAllText(existingPath, "before");
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.ReplaceExisting("View.axaml", "before", "generated"),
                    WorkspaceFileChangeRequest.CreateNew("ViewModel.cs", "new file"),
                ]);
            File.WriteAllText(existingPath, "external edit");

            WorkspaceFileChangeConflictException exception = Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(
                () => service.Apply(proposal, confirmed: true));

            Assert.AreEqual("View.axaml", exception.RelativePath);
            Assert.AreEqual("external edit", File.ReadAllText(existingPath));
            Assert.IsFalse(File.Exists(newPath));
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Apply_RechecksEachFileDuringCommit(bool changeSecondFile)
    {
        WithTemporaryDirectory(root =>
        {
            string firstPath = Path.Combine(root, "First.cs");
            string secondPath = Path.Combine(root, "Second.cs");
            File.WriteAllText(firstPath, "first");
            File.WriteAllText(secondPath, "second");
            CommitInterleavingProvider provider = new();
            WorkspaceFileChangeService service = new(provider);
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.ReplaceExisting("First.cs", "first", "renamed first"),
                    WorkspaceFileChangeRequest.ReplaceExisting("Second.cs", "second", "renamed second"),
                ]);
            provider.OnFirstCommitCheck = changeSecondFile
                ? () => File.WriteAllText(secondPath, "external edit")
                : null;
            provider.BeginApply();

            if (changeSecondFile)
            {
                Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(() => service.Apply(proposal, confirmed: true));
                Assert.AreEqual("first", File.ReadAllText(firstPath));
                Assert.AreEqual("external edit", File.ReadAllText(secondPath));
            }
            else
            {
                service.Apply(proposal, confirmed: true);
                Assert.AreEqual("renamed first", File.ReadAllText(firstPath));
                Assert.AreEqual("renamed second", File.ReadAllText(secondPath));
            }
        });
    }

    [TestMethod]
    public void Apply_RollsBackEarlierFilesWhenLaterFileChangesAfterPartialCommit()
    {
        WithTemporaryDirectory(root =>
        {
            string firstPath = Path.Combine(root, "First.cs");
            string secondPath = Path.Combine(root, "Second.cs");
            File.WriteAllText(firstPath, "first");
            File.WriteAllText(secondPath, "second");
            CommitInterleavingProvider provider = new();
            WorkspaceFileChangeService service = new(provider);
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.ReplaceExisting("First.cs", "first", "renamed first"),
                    WorkspaceFileChangeRequest.ReplaceExisting("Second.cs", "second", "renamed second"),
                ]);
            provider.OnSecondCommitCheck = () =>
            {
                Assert.AreEqual("renamed first", File.ReadAllText(firstPath));
                File.WriteAllText(secondPath, "external edit");
            };
            provider.BeginApply();

            WorkspaceFileChangeConflictException exception = Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(
                () => service.Apply(proposal, confirmed: true));

            Assert.AreEqual("Second.cs", exception.RelativePath);
            Assert.AreEqual("first", File.ReadAllText(firstPath));
            Assert.AreEqual("external edit", File.ReadAllText(secondPath));
            Assert.IsFalse(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
        });
    }

    [TestMethod]
    public void ApplyUndoRedo_PreservesDirtyOpenDocumentAndSavedSnapshots()
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "View.axaml");
            File.WriteAllText(path, "saved");
            ToggleSynchronizationProvider provider = new(path)
            {
                Content = "dirty editor buffer",
                SavedContent = "saved",
            };
            WorkspaceFileChangeService service = new(provider);
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.ReplaceExisting(
                    "View.axaml",
                    "saved",
                    "reviewed result",
                    expectedOpenDocumentContent: "dirty editor buffer")]);

            service.Apply(proposal, confirmed: true);
            Assert.AreEqual("reviewed result", File.ReadAllText(path));
            Assert.AreEqual("reviewed result", provider.Content);
            Assert.AreEqual("reviewed result", provider.SavedContent);
            Assert.IsFalse(provider.IsDirty);

            Assert.IsTrue(service.Undo());
            Assert.AreEqual("saved", File.ReadAllText(path));
            Assert.AreEqual("dirty editor buffer", provider.Content);
            Assert.AreEqual("saved", provider.SavedContent);
            Assert.IsTrue(provider.IsDirty);

            Assert.IsTrue(service.Redo());
            Assert.AreEqual("reviewed result", provider.Content);
            Assert.AreEqual("reviewed result", provider.SavedContent);
            Assert.IsFalse(provider.IsDirty);
        });
    }

    [TestMethod]
    public void Apply_RejectsRequiredEditorClosedAfterItsFileWasReplaced()
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            InterleavingDocuments documents = new();
            documents.Open(first, "dirty", "first");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first", "dirty"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second"),
            ]);
            documents.BeginChecks(6, () => documents.Close(first));

            Assert.ThrowsExactly<WorkspaceOpenDocumentException>(() => service.Apply(proposal, true));

            Assert.AreEqual("first", File.ReadAllText(first));
            Assert.AreEqual("second", File.ReadAllText(second));
            Assert.AreEqual("dirty", documents.Get(first).Content);
            Assert.IsFalse(service.CanUndo);
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Apply_RejectsEditorTransitionAfterStaging(bool closeReviewedEditor)
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            InterleavingDocuments documents = new();
            if (closeReviewedEditor) documents.Open(first, "dirty", "first");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first", closeReviewedEditor ? "dirty" : null),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second"),
            ]);
            documents.BeginChecks(3, () =>
            {
                Assert.AreEqual(2, Directory.GetFiles(root, ".avln-change-*.tmp").Length);
                if (closeReviewedEditor) documents.Close(first);
                else documents.Open(first, "new user edit", "first");
            });

            WorkspaceOpenDocumentException exception = Assert.ThrowsExactly<WorkspaceOpenDocumentException>(
                () => service.Apply(proposal, true));

            Assert.AreEqual("First.txt", exception.RelativePath);
            Assert.AreEqual("first", File.ReadAllText(first));
            Assert.AreEqual("second", File.ReadAllText(second));
            Assert.AreEqual(closeReviewedEditor ? "dirty" : "new user edit", documents.Get(first).Content);
            Assert.IsFalse(service.CanUndo);
        });
    }

    [TestMethod]
    public void Apply_RejectsUnsupportedEditorOpenedAfterItsFileWasReplaced()
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            LateOpenProvider documents = new(first);
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second"),
            ]);
            documents.BeginChecks();

            Assert.ThrowsExactly<WorkspaceOpenDocumentException>(() => service.Apply(proposal, true));

            Assert.AreEqual("first", File.ReadAllText(first));
            Assert.AreEqual("second", File.ReadAllText(second));
            Assert.IsFalse(service.CanUndo);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Apply_MultipleOpenEditorsHandleEditsDuringSynchronization(bool editAlreadySynchronized)
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            InterleavingDocuments documents = new();
            documents.Open(first, "dirty-first", "first");
            documents.Open(second, "dirty-second", "second");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first", "dirty-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second", "dirty-second"),
            ]);
            documents.OnApplied = path =>
            {
                if (path == (editAlreadySynchronized ? second : first))
                {
                    documents.OnApplied = null;
                    documents.Get(editAlreadySynchronized ? first : second).Content = "new user edit";
                }
            };

            if (editAlreadySynchronized)
            {
                AggregateException exception = Assert.ThrowsExactly<AggregateException>(() => service.Apply(proposal, true));
                StringAssert.Contains(exception.Message, "rollback was incomplete");
                StringAssert.Contains(exception.ToString(), "First.txt");
                Assert.AreEqual("new user edit", documents.Get(first).Content);
                Assert.AreEqual("after-first", documents.Get(first).Saved);
                Assert.AreEqual("dirty-second", documents.Get(second).Content);
                Assert.AreEqual("second", documents.Get(second).Saved);
            }
            else
            {
                Assert.ThrowsExactly<WorkspaceOpenDocumentException>(() => service.Apply(proposal, true));
                Assert.AreEqual("dirty-first", documents.Get(first).Content);
                Assert.AreEqual("first", documents.Get(first).Saved);
                Assert.AreEqual("new user edit", documents.Get(second).Content);
                Assert.AreEqual("second", documents.Get(second).Saved);
            }

            Assert.AreEqual("first", File.ReadAllText(first));
            Assert.AreEqual("second", File.ReadAllText(second));
            Assert.IsFalse(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
        });
    }

    [TestMethod]
    public void ApplyUndoRedo_SynchronizesMultipleDirtyEditors()
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            InterleavingDocuments documents = new();
            documents.Open(first, "dirty-first", "first");
            documents.Open(second, "dirty-second", "second");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first", "dirty-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second", "dirty-second"),
            ]);

            service.Apply(proposal, true);
            Assert.AreEqual("after-first", documents.Get(first).Content);
            Assert.AreEqual("after-second", documents.Get(second).Content);
            Assert.IsTrue(service.Undo());
            Assert.AreEqual("dirty-first", documents.Get(first).Content);
            Assert.AreEqual("first", documents.Get(first).Saved);
            Assert.AreEqual("dirty-second", documents.Get(second).Content);
            Assert.AreEqual("second", documents.Get(second).Saved);
            Assert.IsTrue(service.Redo());
            Assert.AreEqual("after-first", File.ReadAllText(first));
            Assert.AreEqual("after-second", File.ReadAllText(second));
            Assert.AreEqual("after-first", documents.Get(first).Content);
            Assert.AreEqual("after-second", documents.Get(second).Content);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Apply_RollsBackOrReportsEditorMutationWhenSynchronizationThrows(bool newerEdit)
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            InterleavingDocuments documents = new();
            documents.Open(first, "dirty-first", "first");
            documents.Open(second, "dirty-second", "second");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first", "dirty-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second", "dirty-second"),
            ]);
            documents.OnApplied = path =>
            {
                if (path != second) return;
                documents.OnApplied = null;
                if (newerEdit) documents.Get(second).Content = "new user edit";
                throw new IOException("Synchronization event failed.");
            };

            if (newerEdit)
            {
                AggregateException exception = Assert.ThrowsExactly<AggregateException>(() => service.Apply(proposal, true));
                StringAssert.Contains(exception.Message, "rollback was incomplete");
                Assert.AreEqual("new user edit", documents.Get(second).Content);
                Assert.AreEqual("after-second", documents.Get(second).Saved);
            }
            else
            {
                Assert.ThrowsExactly<IOException>(() => service.Apply(proposal, true));
                Assert.AreEqual("dirty-second", documents.Get(second).Content);
                Assert.AreEqual("second", documents.Get(second).Saved);
            }

            Assert.AreEqual("dirty-first", documents.Get(first).Content);
            Assert.AreEqual("first", documents.Get(first).Saved);
            Assert.AreEqual("first", File.ReadAllText(first));
            Assert.AreEqual("second", File.ReadAllText(second));
            Assert.IsFalse(service.CanUndo);
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void UndoRedo_ReportsEditToPreviouslySynchronizedEditor(bool undo)
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            InterleavingDocuments documents = new();
            documents.Open(first, "dirty-first", "first");
            documents.Open(second, "dirty-second", "second");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first", "dirty-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second", "dirty-second"),
            ]);
            service.Apply(proposal, true);
            if (!undo) Assert.IsTrue(service.Undo());
            documents.OnApplied = path =>
            {
                if (path == second)
                {
                    documents.OnApplied = null;
                    documents.Get(first).Content = "new user edit";
                }

            };

            AggregateException exception = Assert.ThrowsExactly<AggregateException>(() =>
            {
                if (undo) service.Undo();
                else service.Redo();
            });

            StringAssert.Contains(exception.Message, "rollback was incomplete");
            Assert.AreEqual("new user edit", documents.Get(first).Content);
            Assert.AreEqual(undo ? "first" : "after-first", documents.Get(first).Saved);
            Assert.AreEqual(undo ? "after-second" : "dirty-second", documents.Get(second).Content);
            Assert.AreEqual(undo ? "after-second" : "second", documents.Get(second).Saved);
            Assert.AreEqual(undo ? "after-first" : "first", File.ReadAllText(first));
            Assert.AreEqual(undo ? "after-second" : "second", File.ReadAllText(second));
            Assert.AreEqual(undo, service.CanUndo);
            Assert.AreEqual(!undo, service.CanRedo);
        });
    }

    [TestMethod]
    [DataRow("apply", "edit")]
    [DataRow("apply", "none")]
    [DataRow("undo", "edit")]
    [DataRow("redo", "edit")]
    [DataRow("undo", "none")]
    [DataRow("redo", "none")]
    [DataRow("undo", "closed")]
    [DataRow("redo", "replacement")]
    public void Rollback_RechecksEditorsAfterLaterRollbackStep(string operation, string laterChange)
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            InterleavingDocuments documents = new();
            documents.Open(first, "dirty-first", "first");
            documents.Open(second, "dirty-second", "second");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first", "dirty-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second", "dirty-second"),
            ]);
            if (operation != "apply") service.Apply(proposal, true);
            if (operation == "redo") Assert.IsTrue(service.Undo());

            using ManualResetEventSlim rollbackGate = new();
            using ManualResetEventSlim continueRollback = new();
            bool failing = false;
            documents.OnApplied = path =>
            {
                if (!failing && path == second)
                {
                    failing = true;
                    throw new IOException("Synchronization event failed.");
                }

                if (failing && path == first)
                {
                    rollbackGate.Set();
                    if (!continueRollback.Wait(TimeSpan.FromSeconds(30)))
                        throw new TimeoutException("Timed out waiting to continue rollback.");
                }

            };

            Task<Exception?> execution = Task.Run(() =>
            {
                try
                {
                    if (operation == "apply") service.Apply(proposal, true);
                    else if (operation == "undo") service.Undo();
                    else service.Redo();
                    return null;
                }
                catch (Exception exception) { return exception; }
            });
            try
            {
                Assert.IsTrue(rollbackGate.Wait(TimeSpan.FromSeconds(30)), "Rollback did not reach the gate.");
                if (laterChange == "edit") documents.Get(second).Content = "later user edit";
                else if (laterChange == "closed") documents.Close(second);
                else if (laterChange == "replacement") documents.Open(second, "replacement editor", "second");
            }
            finally { continueRollback.Set(); }

            Exception? result = execution.GetAwaiter().GetResult();
            if (laterChange == "none")
            {
                Assert.IsInstanceOfType<IOException>(result);
                Assert.AreEqual("Synchronization event failed.", result.Message);
            }
            else
            {
                Assert.IsInstanceOfType<AggregateException>(result);
                StringAssert.Contains(result.Message, "rollback was incomplete");
                StringAssert.Contains(result.ToString(), "Second.txt");
            }

            string originalFirst = operation == "undo" ? "after-first" : "first";
            string originalSecond = operation == "undo" ? "after-second" : "second";
            Assert.AreEqual(originalFirst, File.ReadAllText(first));
            Assert.AreEqual(originalSecond, File.ReadAllText(second));
            Assert.AreEqual(operation == "undo" ? "after-first" : "dirty-first", documents.Get(first).Content);
            Assert.AreEqual(laterChange switch
            {
                "edit" => "later user edit",
                "replacement" => "replacement editor",
                _ => operation == "undo" ? "after-second" : "dirty-second",
            }, documents.Get(second).Content);
            Assert.AreEqual(operation == "undo" ? "after-first" : "first", documents.Get(first).Saved);
            Assert.AreEqual(laterChange == "replacement" ? "second" : operation == "undo" ? "after-second" : "second", documents.Get(second).Saved);
            Assert.AreEqual(operation == "undo", service.CanUndo);
            Assert.AreEqual(operation == "redo", service.CanRedo);
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void UndoRedo_RollsBackEditorMutationWhenSynchronizationThrows(bool undo)
    {
        WithTemporaryDirectory(root =>
        {
            string first = Path.Combine(root, "First.txt");
            string second = Path.Combine(root, "Second.txt");
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            InterleavingDocuments documents = new();
            documents.Open(first, "dirty-first", "first");
            documents.Open(second, "dirty-second", "second");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "after-first", "dirty-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "after-second", "dirty-second"),
            ]);
            service.Apply(proposal, true);
            if (!undo) Assert.IsTrue(service.Undo());
            documents.OnApplied = path =>
            {
                if (path != second) return;
                documents.OnApplied = null;
                throw new IOException("Synchronization event failed.");
            };

            Assert.ThrowsExactly<IOException>(() =>
            {
                if (undo) service.Undo();
                else service.Redo();
            });

            Assert.AreEqual(undo ? "after-first" : "dirty-first", documents.Get(first).Content);
            Assert.AreEqual(undo ? "after-second" : "dirty-second", documents.Get(second).Content);
            Assert.AreEqual(undo ? "after-second" : "second", documents.Get(second).Saved);
            Assert.AreEqual(undo ? "after-first" : "first", File.ReadAllText(first));
            Assert.AreEqual(undo ? "after-second" : "second", File.ReadAllText(second));
            Assert.AreEqual(undo, service.CanUndo);
            Assert.AreEqual(!undo, service.CanRedo);
        });
    }

    [TestMethod]
    public void Prepare_EnforcesCreateAndReplacePreconditions()
    {
        WithTemporaryDirectory(root =>
        {
            string existingPath = Path.Combine(root, "View.axaml");
            File.WriteAllText(existingPath, "current");
            WorkspaceFileChangeService service = CreateService();

            WorkspaceFileChangeConflictException createConflict =
                Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(() => service.Prepare(
                    root,
                    [WorkspaceFileChangeRequest.CreateNew("View.axaml", "replacement")]));
            WorkspaceFileChangeConflictException mismatchConflict =
                Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(() => service.Prepare(
                    root,
                    [WorkspaceFileChangeRequest.ReplaceExisting("View.axaml", "stale", "replacement")]));
            WorkspaceFileChangeConflictException missingConflict =
                Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(() => service.Prepare(
                    root,
                    [WorkspaceFileChangeRequest.ReplaceExisting("Missing.axaml", "expected", "replacement")]));

            Assert.AreEqual("View.axaml", createConflict.RelativePath);
            Assert.AreEqual("View.axaml", mismatchConflict.RelativePath);
            Assert.AreEqual("Missing.axaml", missingConflict.RelativePath);
            Assert.AreEqual("current", File.ReadAllText(existingPath));
        });
    }

    [TestMethod]
    public void Apply_PreservesFileCreatedAfterPreparation()
    {
        WithTemporaryDirectory(root =>
        {
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.CreateNew("ViewModel.cs", "generated")]);
            string path = Path.Combine(root, "ViewModel.cs");
            const string externalContent = "created by another process";
            File.WriteAllText(path, externalContent);

            WorkspaceFileChangeConflictException exception =
                Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(
                    () => service.Apply(proposal, confirmed: true));

            Assert.AreEqual("ViewModel.cs", exception.RelativePath);
            Assert.AreEqual(externalContent, File.ReadAllText(path));
        });
    }

    [TestMethod]
    public void UndoRedo_RestoresOriginalBytesAndMixedFileExistence()
    {
        WithTemporaryDirectory(root =>
        {
            string existingPath = Path.Combine(root, "View.axaml");
            string nestedDirectory = Path.Combine(root, "ViewModels");
            string generatedPath = Path.Combine(nestedDirectory, "ViewModel.cs");
            byte[] originalBytes = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("before")];
            byte[] updatedBytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("after")];
            File.WriteAllBytes(existingPath, originalBytes);
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.ReplaceExisting("View.axaml", "before", "after"),
                    WorkspaceFileChangeRequest.CreateNew(Path.Combine("ViewModels", "ViewModel.cs"), "generated"),
                ]);

            service.Apply(proposal, confirmed: true);
            Assert.IsTrue(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
            Assert.IsTrue(File.Exists(generatedPath));
            CollectionAssert.AreEqual(updatedBytes, File.ReadAllBytes(existingPath));

            Assert.IsTrue(service.Undo());
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(existingPath));
            Assert.IsFalse(File.Exists(generatedPath));
            Assert.IsFalse(Directory.Exists(nestedDirectory));
            Assert.IsFalse(service.CanUndo);
            Assert.IsTrue(service.CanRedo);

            Assert.IsTrue(service.Redo());
            Assert.AreEqual("after", File.ReadAllText(existingPath));
            CollectionAssert.AreEqual(updatedBytes, File.ReadAllBytes(existingPath));
            Assert.AreEqual("generated", File.ReadAllText(generatedPath));
            Assert.IsTrue(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
        });
    }

    [TestMethod]
    public void ApplyUndoRedo_PreservesExistingUnicodeEncoding()
    {
        WithTemporaryDirectory(root =>
        {
            Encoding[] encodings =
            [
                new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
                new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
                new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
                new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
            ];
            const string original = "Before \u00e4";
            const string updated = "After \u03a9";

            foreach (Encoding encoding in encodings)
            {
                string path = Path.Combine(root, "Sample.txt");
                byte[] originalBytes = [.. encoding.GetPreamble(), .. encoding.GetBytes(original)];
                byte[] updatedBytes = [.. encoding.GetPreamble(), .. encoding.GetBytes(updated)];
                File.WriteAllBytes(path, originalBytes);
                WorkspaceFileChangeService service = CreateService();
                WorkspaceFileChangeProposal proposal = service.Prepare(
                    root,
                    [WorkspaceFileChangeRequest.ReplaceExisting("Sample.txt", original, updated)]);

                service.Apply(proposal, confirmed: true);
                CollectionAssert.AreEqual(updatedBytes, File.ReadAllBytes(path), encoding.WebName);
                Assert.IsTrue(service.Undo());
                CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(path), encoding.WebName);
                Assert.IsTrue(service.Redo());
                CollectionAssert.AreEqual(updatedBytes, File.ReadAllBytes(path), encoding.WebName);
            }
        });
    }

    [TestMethod]
    public void Prepare_RejectsInvalidUnicodeWithoutChangingTheFile()
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "Invalid.txt");
            WorkspaceFileChangeService service = CreateService();
            byte[][] invalidFiles =
            [
                [0xC3, 0x28],
                [0xEF, 0xBB, 0xBF, 0xC3, 0x28],
                [0xFF, 0xFE, 0x61],
                [0xFE, 0xFF, 0xD8, 0x00],
                [0xFF, 0xFE, 0x00, 0x00, 0x00, 0x00, 0x11, 0x00],
                [0x00, 0x00, 0xFE, 0xFF, 0x00, 0x11, 0x00, 0x00],
            ];
            foreach (byte[] originalBytes in invalidFiles)
            {
                File.WriteAllBytes(path, originalBytes);
                InvalidDataException exception = Assert.ThrowsExactly<InvalidDataException>(() => service.Prepare(
                    root,
                    [WorkspaceFileChangeRequest.ReplaceExisting("Invalid.txt", "expected", "new")]));
                StringAssert.Contains(exception.Message, "Invalid.txt");
                CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(path));
                Assert.IsFalse(service.CanUndo);
            }

            File.WriteAllText(path, "valid");
            Assert.ThrowsExactly<InvalidDataException>(() => service.Prepare(
                root,
                [WorkspaceFileChangeRequest.ReplaceExisting("Invalid.txt", "valid", "\uD800")]));
            Assert.AreEqual("valid", File.ReadAllText(path));
            Assert.IsFalse(service.CanUndo);
        });
    }

    [TestMethod]
    public void Apply_WhenHistoryLimitIsExceeded_ReportsThatChangeCannotBeUndone()
    {
        WithTemporaryDirectory(root =>
        {
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeProposal initialProposal = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.CreateNew("Initial.cs", "initial")]);
            service.Apply(initialProposal, confirmed: true);
            Assert.IsTrue(service.CanUndo);

            string largeContent = new('x', 32 * 1024 * 1024 + 1);
            WorkspaceFileChangeProposal largeProposal = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.CreateNew("Large.cs", largeContent)]);
            service.Apply(largeProposal, confirmed: true);

            Assert.IsTrue(File.Exists(Path.Combine(root, "Large.cs")));
            Assert.IsFalse(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
            StringAssert.Contains(service.HistoryWarning, "exceeded the 32 MiB undo-history limit");
        });
    }

    [TestMethod]
    public void Undo_RejectsAnyStaleFileBeforeChangingTheTransaction()
    {
        WithTemporaryDirectory(root =>
        {
            File.WriteAllText(Path.Combine(root, "First.txt"), "first");
            File.WriteAllText(Path.Combine(root, "Second.txt"), "second");
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "generated-first"),
                    WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "second", "generated-second"),
                ]);
            service.Apply(proposal, confirmed: true);
            File.WriteAllText(Path.Combine(root, "Second.txt"), "external edit");

            WorkspaceFileChangeConflictException exception =
                Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(() => service.Undo());

            Assert.AreEqual("Second.txt", exception.RelativePath);
            Assert.AreEqual("generated-first", File.ReadAllText(Path.Combine(root, "First.txt")));
            Assert.AreEqual("external edit", File.ReadAllText(Path.Combine(root, "Second.txt")));
            Assert.IsTrue(service.CanUndo);
        });
    }

    [TestMethod]
    public void Undo_RollsBackFileWhenOpenDocumentCannotBeSynchronized()
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "View.axaml");
            File.WriteAllText(path, "before");
            ToggleSynchronizationProvider documents = new(path);
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.ReplaceExisting("View.axaml", "before", "generated")]);
            service.Apply(proposal, confirmed: true);
            documents.FailNextChange = true;

            Assert.ThrowsExactly<IOException>(() => service.Undo());

            Assert.AreEqual("generated", File.ReadAllText(path));
            Assert.AreEqual("generated", documents.Content);
            Assert.IsTrue(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
        });
    }

    [TestMethod]
    [DataRow("apply", false, "edit")]
    [DataRow("apply", false, "delete")]
    [DataRow("apply", true, "recreate")]
    [DataRow("undo", false, "edit")]
    [DataRow("undo", true, "delete")]
    [DataRow("redo", false, "delete")]
    [DataRow("redo", true, "recreate")]
    [DataRow("apply", false, "none")]
    [DataRow("apply", true, "none")]
    [DataRow("undo", false, "none")]
    [DataRow("undo", true, "none")]
    [DataRow("redo", false, "none")]
    [DataRow("redo", true, "none")]
    [DataRow("apply", false, "identical")]
    [DataRow("redo", true, "directory")]
    public void Rollback_RechecksFilesAfterLaterRollbackStep(string operation, bool newFile, string mutation)
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "Target.txt");
            string openPath = Path.Combine(root, "Open.txt");
            UnicodeEncoding encoding = new(false, true, true);
            byte[] original = [.. encoding.GetPreamble(), .. encoding.GetBytes("before-λ")];
            if (!newFile) File.WriteAllBytes(path, original);
            File.WriteAllText(openPath, "before");
            InterleavingDocuments documents = new();
            documents.Open(openPath, "before", "before");
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                newFile
                    ? WorkspaceFileChangeRequest.CreateNew("Target.txt", "generated-😀")
                    : WorkspaceFileChangeRequest.ReplaceExisting("Target.txt", "before-λ", "generated-😀"),
                WorkspaceFileChangeRequest.ReplaceExisting("Open.txt", "before", "after"),
            ]);
            if (operation != "apply") service.Apply(proposal, true);
            byte[]? undoBytes = operation == "undo" ? File.ReadAllBytes(path) : null;
            if (operation == "redo") Assert.IsTrue(service.Undo());

            bool expectedExists = operation == "undo" || !newFile;
            byte[]? expectedBytes = operation == "undo" ? undoBytes : newFile ? null : original;
            using ManualResetEventSlim gate = new();
            using ManualResetEventSlim resume = new();
            bool failing = false;
            bool gated = false;
            documents.OnApplied = _ =>
            {
                if (!failing)
                {
                    failing = true;
                    throw new IOException("Synchronization event failed.");
                }
            };
            documents.OnCanApply = _ =>
            {
                if (failing && !gated && File.Exists(path) == expectedExists
                    && (!expectedExists || File.ReadAllBytes(path).AsSpan().SequenceEqual(expectedBytes)))
                {
                    gated = true;
                    gate.Set();
                    if (!resume.Wait(TimeSpan.FromSeconds(30)))
                        throw new TimeoutException("Timed out waiting to continue rollback.");
                }
            };

            Task<Exception?> execution = Task.Run(() =>
            {
                try
                {
                    if (operation == "apply") service.Apply(proposal, true);
                    else if (operation == "undo") service.Undo();
                    else service.Redo();
                    return null;
                }
                catch (Exception exception) { return exception; }
            });
            try
            {
                Assert.IsTrue(gate.Wait(TimeSpan.FromSeconds(30)), "Rollback did not reach the gate.");
                if (mutation == "edit" || mutation == "recreate") File.WriteAllText(path, "external-Ω");
                else if (mutation == "delete") File.Delete(path);
                else if (mutation == "identical")
                {
                    File.Delete(path);
                    File.WriteAllBytes(path, expectedBytes!);
                }
                else if (mutation == "directory") Directory.CreateDirectory(path);
            }
            finally
            {
                resume.Set();
                execution.GetAwaiter().GetResult();
            }

            Exception? result = execution.GetAwaiter().GetResult();
            if (mutation is "none" or "identical")
            {
                Assert.IsInstanceOfType<IOException>(result);
                Assert.AreEqual("Synchronization event failed.", result.Message);
            }
            else
            {
                Assert.IsInstanceOfType<AggregateException>(result);
                StringAssert.Contains(result.Message, "rollback was incomplete");
                StringAssert.Contains(result.ToString(), "Target.txt");
                StringAssert.Contains(result.ToString(), "Synchronization event failed.");
            }

            if (mutation is "edit" or "recreate") Assert.AreEqual("external-Ω", File.ReadAllText(path));
            else if (mutation == "delete") Assert.IsFalse(File.Exists(path));
            else if (mutation == "directory") Assert.IsTrue(Directory.Exists(path));
            else if (expectedExists) CollectionAssert.AreEqual(expectedBytes, File.ReadAllBytes(path));
            else Assert.IsFalse(File.Exists(path));
            Assert.AreEqual(operation == "undo" ? "after" : "before", File.ReadAllText(openPath));
            Assert.AreEqual(operation == "undo" ? "after" : "before", documents.Get(openPath).Content);
            Assert.AreEqual(operation == "undo", service.CanUndo);
            Assert.AreEqual(operation == "redo", service.CanRedo);
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void UndoRedo_RollbackPreservesExternalDeletion(bool undo)
    {
        WithTemporaryDirectory(root =>
        {
            string firstPath = Path.Combine(root, "First.txt");
            string secondPath = Path.Combine(root, "Second.txt");
            File.WriteAllText(firstPath, "first");
            File.WriteAllText(secondPath, "before");
            ToggleSynchronizationProvider documents = new(secondPath);
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "generated-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "before", "generated"),
            ]);
            service.Apply(proposal, confirmed: true);
            if (!undo) Assert.IsTrue(service.Undo());
            documents.OnNextChange = () =>
            {
                File.Delete(firstPath);
                documents.Content = "external editor edit";
                throw new IOException("The open document snapshot is stale.");
            };

            AggregateException exception = Assert.ThrowsExactly<AggregateException>(() =>
            {
                if (undo) service.Undo();
                else service.Redo();
            });

            StringAssert.Contains(exception.Message, "rollback was incomplete");
            StringAssert.Contains(exception.ToString(), "First.txt' was removed during rollback");
            Assert.IsFalse(File.Exists(firstPath));
            Assert.AreEqual(undo ? "generated" : "before", File.ReadAllText(secondPath));
            Assert.AreEqual("external editor edit", documents.Content);
            Assert.AreEqual(undo ? "generated" : "before", documents.SavedContent);
            Assert.AreEqual(undo, service.CanUndo);
            Assert.AreEqual(!undo, service.CanRedo);
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Undo_RollbackRestoresDeletedFileOnlyWhenNotRecreated(bool recreated)
    {
        WithTemporaryDirectory(root =>
        {
            string firstPath = Path.Combine(root, "New.txt");
            string secondPath = Path.Combine(root, "Second.txt");
            File.WriteAllText(secondPath, "before");
            ToggleSynchronizationProvider documents = new(secondPath);
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.CreateNew("New.txt", "generated-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "before", "generated"),
            ]);
            service.Apply(proposal, confirmed: true);
            documents.OnNextChange = () =>
            {
                if (recreated) File.WriteAllText(firstPath, "external");
                throw new IOException("Simulated editor synchronization failure.");
            };

            if (recreated) Assert.ThrowsExactly<AggregateException>(() => service.Undo());
            else Assert.ThrowsExactly<IOException>(() => service.Undo());

            Assert.AreEqual(recreated ? "external" : "generated-first", File.ReadAllText(firstPath));
            Assert.AreEqual("generated", File.ReadAllText(secondPath));
            Assert.AreEqual("generated", documents.Content);
            Assert.IsTrue(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
        });
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("external")]
    public void Undo_RollbackPreservesRecreatedFileEvenWhenEmpty(string externalContent)
    {
        WithTemporaryDirectory(root =>
        {
            string newPath = Path.Combine(root, "New.txt");
            string openPath = Path.Combine(root, "Open.txt");
            File.WriteAllText(openPath, "before");
            ToggleSynchronizationProvider documents = new(openPath);
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.CreateNew("New.txt", "generated"),
                WorkspaceFileChangeRequest.ReplaceExisting("Open.txt", "before", "after"),
            ]);
            service.Apply(proposal, confirmed: true);
            documents.OnNextChange = () =>
            {
                File.WriteAllText(newPath, externalContent);
                throw new IOException("Simulated editor synchronization failure.");
            };

            AggregateException exception = Assert.ThrowsExactly<AggregateException>(() => service.Undo());

            StringAssert.Contains(exception.Message, "rollback was incomplete");
            Assert.AreEqual(externalContent, File.ReadAllText(newPath));
            Assert.AreEqual("after", File.ReadAllText(openPath));
            Assert.AreEqual("after", documents.Content);
            Assert.IsTrue(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
            Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(() => service.Undo());
            Assert.AreEqual(externalContent, File.ReadAllText(newPath));
        });
    }

    [TestMethod]
    public void Redo_RollbackPreservesExternallyModifiedNewFile()
    {
        WithTemporaryDirectory(root =>
        {
            string newPath = Path.Combine(root, "Generated", "New.txt");
            string openPath = Path.Combine(root, "Open.txt");
            File.WriteAllText(openPath, "before");
            ToggleSynchronizationProvider documents = new(openPath);
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                WorkspaceFileChangeRequest.CreateNew(Path.Combine("Generated", "New.txt"), "generated"),
                WorkspaceFileChangeRequest.ReplaceExisting("Open.txt", "before", "after"),
            ]);
            service.Apply(proposal, confirmed: true);
            Assert.IsTrue(service.Undo());
            Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(newPath)));
            documents.OnNextChange = () =>
            {
                File.WriteAllText(newPath, "external edit");
                throw new IOException("Simulated editor synchronization failure.");
            };

            AggregateException exception = Assert.ThrowsExactly<AggregateException>(() => service.Redo());

            StringAssert.Contains(exception.Message, "rollback was incomplete");
            StringAssert.Contains(exception.ToString(), "created by another process");
            Assert.AreEqual("external edit", File.ReadAllText(newPath));
            Assert.AreEqual("before", File.ReadAllText(openPath));
            Assert.AreEqual("before", documents.Content);
            Assert.AreEqual("before", documents.SavedContent);
            Assert.IsFalse(service.CanUndo);
            Assert.IsTrue(service.CanRedo);
            Assert.ThrowsExactly<WorkspaceFileChangeConflictException>(() => service.Redo());
            Assert.AreEqual("external edit", File.ReadAllText(newPath));
        });
    }

    [TestMethod]
    public void ApplyAfterUndo_ClearsRedoHistoryAndResetClearsUndoHistory()
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "View.txt");
            File.WriteAllText(path, "before");
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeProposal first = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.ReplaceExisting("View.txt", "before", "first")]);
            service.Apply(first, confirmed: true);
            Assert.IsTrue(service.Undo());

            WorkspaceFileChangeProposal second = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.ReplaceExisting("View.txt", "before", "second")]);
            service.Apply(second, confirmed: true);

            Assert.IsFalse(service.CanRedo);
            Assert.IsTrue(service.CanUndo);
            service.ResetHistory();
            Assert.IsFalse(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
        });
    }

    [TestMethod]
    public void Prepare_RejectsPathsOutsideWorkspace()
    {
        WithTemporaryDirectory(root =>
        {
            WorkspaceFileChangeService service = CreateService();
            string[] paths = ["../outside.cs", "nested/../../outside.cs", "C:\\outside.cs", "/outside.cs"];
            foreach (string relativePath in paths)
            {
                Assert.ThrowsExactly<ArgumentException>(() => service.Prepare(
                    root,
                    [WorkspaceFileChangeRequest.CreateNew(relativePath, "content")]));
            }
        });
    }

    [TestMethod]
    public void Prepare_RejectsDuplicateTargetsAndFileAsDestinationDirectory()
    {
        WithTemporaryDirectory(root =>
        {
            WorkspaceFileChangeService service = CreateService();

            Assert.ThrowsExactly<InvalidDataException>(() => service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.CreateNew("View.axaml", "one"),
                    WorkspaceFileChangeRequest.CreateNew("View.axaml", "two"),
                ]));
            File.WriteAllText(Path.Combine(root, "Views"), "not a directory");
            Assert.ThrowsExactly<IOException>(() => service.Prepare(
                root,
                [WorkspaceFileChangeRequest.CreateNew(Path.Combine("Views", "View.axaml"), "content")]));
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Prepare_RejectsFileTargetsThatContainOtherTargets(bool parentFirst)
    {
        WithTemporaryDirectory(root =>
        {
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeRequest parent = WorkspaceFileChangeRequest.CreateNew("Generated", "file");
            WorkspaceFileChangeRequest child = WorkspaceFileChangeRequest.CreateNew(
                Path.Combine("Generated", "Child.cs"),
                "child");
            WorkspaceFileChangeRequest[] requests = parentFirst ? [parent, child] : [child, parent];

            InvalidDataException exception = Assert.ThrowsExactly<InvalidDataException>(
                () => service.Prepare(root, requests));

            StringAssert.Contains(exception.Message, "file");
            Assert.IsFalse(File.Exists(Path.Combine(root, "Generated")));
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "Generated")));
            Assert.IsFalse(service.CanUndo);
        });
    }

    [TestMethod]
    public void PrepareAndApply_CreatesMissingSubdirectoriesOnlyAfterConfirmation()
    {
        WithTemporaryDirectory(root =>
        {
            WorkspaceFileChangeService service = CreateService();
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.CreateNew(Path.Combine("Views", "Login.axaml"), "<Window />"),
                    WorkspaceFileChangeRequest.CreateNew(
                        Path.Combine("ViewModels", "LoginViewModel.cs"),
                        "class LoginViewModel { }"),
                ]);
            string viewsDirectory = Path.Combine(root, "Views");
            string viewModelsDirectory = Path.Combine(root, "ViewModels");

            Assert.IsFalse(Directory.Exists(viewsDirectory));
            Assert.IsFalse(Directory.Exists(viewModelsDirectory));
            Assert.ThrowsExactly<InvalidOperationException>(() => service.Apply(proposal, confirmed: false));
            Assert.IsFalse(Directory.Exists(viewsDirectory));

            service.Apply(proposal, confirmed: true);

            Assert.AreEqual("<Window />", File.ReadAllText(Path.Combine(viewsDirectory, "Login.axaml")));
            Assert.AreEqual(
                "class LoginViewModel { }",
                File.ReadAllText(Path.Combine(viewModelsDirectory, "LoginViewModel.cs")));
        });
    }

    [TestMethod]
    public void Apply_RollsBackCreatedSubdirectoriesWhenOpenDocumentSynchronizationFails()
    {
        WithTemporaryDirectory(root =>
        {
            string viewPath = Path.Combine(root, "View.axaml");
            string generatedPath = Path.Combine(root, "ViewModels", "ViewModel.cs");
            File.WriteAllText(viewPath, "before");
            WorkspaceFileChangeService service = new(new FailingOpenDocumentChangeProvider(viewPath));
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [
                    WorkspaceFileChangeRequest.ReplaceExisting("View.axaml", "before", "generated"),
                    WorkspaceFileChangeRequest.CreateNew(
                        Path.Combine("ViewModels", "ViewModel.cs"),
                        "class ViewModel { }"),
                ]);

            Assert.ThrowsExactly<InvalidOperationException>(() => service.Apply(proposal, confirmed: true));

            Assert.AreEqual("before", File.ReadAllText(viewPath));
            Assert.IsFalse(File.Exists(generatedPath));
            Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(generatedPath)));
        });
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void Apply_RollbackPreservesExternalFileChange(bool newFile, bool deleted)
    {
        WithTemporaryDirectory(root =>
        {
            string firstPath = Path.Combine(root, "First.txt");
            string secondPath = Path.Combine(root, "Second.txt");
            if (!newFile) File.WriteAllText(firstPath, "first");
            File.WriteAllText(secondPath, "before");
            ToggleSynchronizationProvider documents = new(secondPath);
            WorkspaceFileChangeService service = new(documents);
            WorkspaceFileChangeProposal proposal = service.Prepare(root,
            [
                newFile
                    ? WorkspaceFileChangeRequest.CreateNew("First.txt", "generated-first")
                    : WorkspaceFileChangeRequest.ReplaceExisting("First.txt", "first", "generated-first"),
                WorkspaceFileChangeRequest.ReplaceExisting("Second.txt", "before", "generated"),
            ]);
            documents.OnNextChange = () =>
            {
                if (deleted) File.Delete(firstPath);
                else File.WriteAllText(firstPath, "external");
                documents.Content = "external editor edit";
                throw new IOException("The open document snapshot is stale.");
            };

            AggregateException exception = Assert.ThrowsExactly<AggregateException>(
                () => service.Apply(proposal, confirmed: true));

            StringAssert.Contains(exception.ToString(), "The file no longer contains the content written by this proposal.");
            if (deleted) Assert.IsFalse(File.Exists(firstPath));
            else Assert.AreEqual("external", File.ReadAllText(firstPath));
            Assert.AreEqual("before", File.ReadAllText(secondPath));
            Assert.AreEqual("external editor edit", documents.Content);
            Assert.AreEqual("before", documents.SavedContent);
            Assert.IsFalse(service.CanUndo);
            Assert.IsFalse(service.CanRedo);
        });
    }

    [TestMethod]
    public void Apply_RollsBackFilesWhenOpenDocumentDoesNotReachProposedSnapshot()
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "View.axaml");
            File.WriteAllText(path, "before");
            WorkspaceFileChangeService service = new(new NonSynchronizingOpenDocumentProvider(path));
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.ReplaceExisting("View.axaml", "before", "generated")]);

            Assert.ThrowsExactly<IOException>(() => service.Apply(proposal, confirmed: true));

            Assert.AreEqual("before", File.ReadAllText(path));
        });
    }

    [TestMethod]
    public void Prepare_RejectsSymbolicLinksThatEscapeWorkspace()
    {
        string parent = Path.Combine(Directory.GetCurrentDirectory(), $"AvlnWorkspaceLinks-{Guid.NewGuid():N}");
        string root = Path.Combine(parent, "workspace");
        string outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        try
        {
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(root, "linked"), outside);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                Assert.Inconclusive($"The current platform does not allow creating a directory symbolic link: {exception.Message}");
                return;
            }

            WorkspaceFileChangeService service = CreateService();
            Assert.ThrowsExactly<IOException>(() => service.Prepare(
                root,
                [WorkspaceFileChangeRequest.CreateNew(Path.Combine("linked", "Outside.cs"), "content")]));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [TestMethod]
    public void Apply_RejectsDocumentOpenedAfterTheProposalWasPrepared()
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "View.axaml");
            File.WriteAllText(path, "before");
            TestOpenDocumentProvider openDocuments = new();
            WorkspaceFileChangeService service = new(openDocuments);
            WorkspaceFileChangeProposal proposal = service.Prepare(
                root,
                [WorkspaceFileChangeRequest.ReplaceExisting("View.axaml", "before", "generated")]);
            openDocuments.Open(path);

            WorkspaceOpenDocumentException exception = Assert.ThrowsExactly<WorkspaceOpenDocumentException>(
                () => service.Apply(proposal, confirmed: true));

            Assert.AreEqual("View.axaml", exception.RelativePath);
            Assert.AreEqual("before", File.ReadAllText(path));
        });
    }

    [TestMethod]
    public void Prepare_RejectsChangesToAlreadyOpenDocuments()
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "View.axaml");
            File.WriteAllText(path, "before");
            TestOpenDocumentProvider openDocuments = new();
            openDocuments.Open(path);
            WorkspaceFileChangeService service = new(openDocuments);

            WorkspaceOpenDocumentException exception = Assert.ThrowsExactly<WorkspaceOpenDocumentException>(
                () => service.Prepare(
                    root,
                    [WorkspaceFileChangeRequest.ReplaceExisting("View.axaml", "before", "generated")]));

            Assert.AreEqual("View.axaml", exception.RelativePath);
            Assert.AreEqual("before", File.ReadAllText(path));
        });
    }

    private static WorkspaceFileChangeService CreateService()
    {
        return new WorkspaceFileChangeService(new TestOpenDocumentProvider());
    }

    private static void WithTemporaryDirectory(Action<string> action)
    {
        string root = Path.Combine(Directory.GetCurrentDirectory(), $"AvlnWorkspaceChanges-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            action(root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class TestOpenDocumentProvider : IWorkspaceOpenDocumentProvider
    {
        private readonly HashSet<string> _openPaths = new(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);

        public bool IsDocumentOpen(string fullPath) => _openPaths.Contains(Path.GetFullPath(fullPath));

        public void Open(string fullPath) => _openPaths.Add(Path.GetFullPath(fullPath));
    }

    private sealed class LateOpenProvider(string path) : IWorkspaceOpenDocumentProvider
    {
        private int _checks;
        private bool _enabled;
        private bool _open;

        public void BeginChecks() => _enabled = true;

        public bool IsDocumentOpen(string fullPath)
        {
            if (_enabled && ++_checks == 6) _open = true;
            return _open && WorkspacePathIdentity.AreEqual(fullPath, path);
        }
    }

    private sealed class InterleavingDocuments : IWorkspaceOpenDocumentChangeProvider
    {
        private readonly Dictionary<string, Document> _documents = new(WorkspacePathIdentity.Comparer);
        private int _checks;
        private int _trigger;
        private Action? _onCheck;
        public Action<string>? OnApplied { get; set; }
        public Action<string>? OnCanApply { get; set; }

        public sealed class Document(string content, string saved)
        {
            public string Content { get; set; } = content;
            public string Saved { get; set; } = saved;
            public bool Open { get; set; } = true;
        }

        public Document Get(string path) => _documents[path];
        public void Open(string path, string content, string saved) => _documents[path] = new(content, saved);
        public void Close(string path) => Get(path).Open = false;
        public void BeginChecks(int trigger, Action action) { _checks = 0; _trigger = trigger; _onCheck = action; }
        public bool IsDocumentOpen(string fullPath)
        {
            if (++_checks == _trigger) _onCheck?.Invoke();
            return _documents.TryGetValue(fullPath, out Document? document) && document.Open;
        }

        public bool CanApplyChange(string fullPath, string expectedContent, string expectedSavedContent)
        {
            OnCanApply?.Invoke(fullPath);
            return _documents.TryGetValue(fullPath, out Document? document) && document.Open
                && document.Content == expectedContent && document.Saved == expectedSavedContent;
        }

        public void ApplyChange(string fullPath, string expectedContent, string expectedSavedContent, string proposedContent, string proposedSavedContent)
        {
            if (!CanApplyChange(fullPath, expectedContent, expectedSavedContent))
                throw new IOException("The open document snapshot is stale.");
            Get(fullPath).Content = proposedContent;
            Get(fullPath).Saved = proposedSavedContent;
            OnApplied?.Invoke(fullPath);
        }
    }

    private sealed class CommitInterleavingProvider : IWorkspaceOpenDocumentProvider
    {
        private int _applyChecks;
        private bool _applying;

        public Action? OnFirstCommitCheck { get; set; }
        public Action? OnSecondCommitCheck { get; set; }

        public void BeginApply() => _applying = true;

        public bool IsDocumentOpen(string fullPath)
        {
            if (!_applying) return false;

            _applyChecks++;
            if (_applyChecks == 5)
            {
                OnFirstCommitCheck?.Invoke();
            }
            else if (_applyChecks == 6)
            {
                OnSecondCommitCheck?.Invoke();
            }

            return false;
        }
    }

    private sealed class FailingOpenDocumentChangeProvider(string openPath)
        : IWorkspaceOpenDocumentChangeProvider
    {
        private readonly string _openPath = Path.GetFullPath(openPath);

        public bool IsDocumentOpen(string fullPath)
        {
            return string.Equals(
                Path.GetFullPath(fullPath),
                _openPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        public bool CanApplyChange(string fullPath, string expectedContent, string expectedSavedContent) =>
            IsDocumentOpen(fullPath) && expectedContent == "before" && expectedSavedContent == "before";

        public void ApplyChange(
            string fullPath,
            string expectedContent,
            string expectedSavedContent,
            string proposedContent,
            string proposedSavedContent)
        {
            throw new InvalidOperationException("Simulated editor synchronization failure.");
        }
    }

    private sealed class NonSynchronizingOpenDocumentProvider(string openPath)
        : IWorkspaceOpenDocumentChangeProvider
    {
        private readonly string _openPath = WorkspacePathIdentity.Normalize(openPath);

        public bool IsDocumentOpen(string fullPath)
        {
            return WorkspacePathIdentity.AreEqual(fullPath, _openPath);
        }

        public bool CanApplyChange(string fullPath, string expectedContent, string expectedSavedContent)
        {
            return IsDocumentOpen(fullPath)
                && string.Equals(expectedContent, "before", StringComparison.Ordinal)
                && string.Equals(expectedSavedContent, "before", StringComparison.Ordinal);
        }

        public void ApplyChange(
            string fullPath,
            string expectedContent,
            string expectedSavedContent,
            string proposedContent,
            string proposedSavedContent)
        {
        }
    }

    private sealed class ToggleSynchronizationProvider(string openPath)
        : IWorkspaceOpenDocumentChangeProvider
    {
        private readonly string _openPath = WorkspacePathIdentity.Normalize(openPath);

        public string Content { get; set; } = "before";

        public string SavedContent { get; set; } = "before";

        public bool IsDirty => !string.Equals(Content, SavedContent, StringComparison.Ordinal);

        public bool FailNextChange { get; set; }

        public Action? OnNextChange { get; set; }

        public bool IsDocumentOpen(string fullPath) => WorkspacePathIdentity.AreEqual(fullPath, _openPath);

        public bool CanApplyChange(string fullPath, string expectedContent, string expectedSavedContent)
        {
            return IsDocumentOpen(fullPath)
                && string.Equals(Content, expectedContent, StringComparison.Ordinal)
                && string.Equals(SavedContent, expectedSavedContent, StringComparison.Ordinal);
        }

        public void ApplyChange(
            string fullPath,
            string expectedContent,
            string expectedSavedContent,
            string proposedContent,
            string proposedSavedContent)
        {
            if (!CanApplyChange(fullPath, expectedContent, expectedSavedContent))
            {
                throw new IOException("The open document snapshot is stale.");
            }

            Action? onNextChange = OnNextChange;
            OnNextChange = null;
            onNextChange?.Invoke();

            if (FailNextChange)
            {
                FailNextChange = false;
                return;
            }

            Content = proposedContent;
            SavedContent = proposedSavedContent;
        }
    }
}
