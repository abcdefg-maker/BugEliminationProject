/*
 * @Author: your name
 * @Description: 跨文件保存、重置、并发编辑与草稿异常的独立验收
 * @Date: 2026-12-15 12:01:30
 */
using System;
using System.Collections.Generic;
using System.IO;
using Bogu.Ide.CLanguage;
using Bogu.Ide.Core;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class PersistenceTests : SessionFixture
    {
        // 仅在外部存储边界重现提交失败与保存期间的玩家编辑。
        private sealed class InterceptingStore : IDraftStore
        {
            private readonly MemoryDraftStore inner = new MemoryDraftStore();
            public Action BeforeCommit;
            public bool Fail;
            public Draft Load(string key) => inner.Load(key);
            public void Commit(string key, long expectedRevision, Draft value)
            {
                if (Fail) throw new IOException("Injected write interruption.");
                BeforeCommit?.Invoke();
                inner.Commit(key, expectedRevision, value);
            }
        }

        [Test]
        public void T04_ResetScopeAndHistorySurviveReopenAsSpecified()
        {
            Session.Editing = true;
            string original = Session.Text(Main);
            Set("comparison", "<=");
            Set("start", "0");
            Set("body", "other", Other);
            string changed = Session.Text(Main);
            Assert.IsTrue(Session.ResetRegion(Main, Find("start").Start));
            StringAssert.Contains("int i = 1; i <=", Session.Text(Main));
            Assert.IsTrue(Session.Undo(Main));
            Assert.AreEqual(changed, Session.Text(Main));
            Assert.IsTrue(Session.ResetFile(Main));
            Assert.AreEqual(original, Session.Text(Main));
            Assert.AreEqual("[other]", Session.Text(Other));
            Assert.IsTrue(Session.Undo(Main));
            Assert.AreEqual(changed, Session.Text(Main));
            Assert.IsTrue(Session.Save());
            Assert.IsTrue(Session.ResetProject());
            Assert.IsFalse(Session.HasChanges);
            Assert.AreEqual(original, Session.Text(Main));
            Assert.AreEqual("[]", Session.Text(Other));
            Assert.IsFalse(Session.Undo(Main));
            Assert.IsFalse(Session.Redo(Other));
            Assert.IsTrue(Session.Close());
            Session.Reopen();
            Assert.AreEqual(original, Session.Text(Main));
            Assert.AreEqual("[]", Session.Text(Other));
        }

        [Test]
        public void T05_AutoSaveGroupsDirtyFilesAndSurvivesSubscriberExceptions()
        {
            Session.Editing = true;
            var notifications = new List<string[]>();
            var reasons = new List<string>();
            Session.AutoSaved += (_, __) => throw new InvalidOperationException("Injected subscriber failure.");
            Session.AutoSaved += (reason, paths) => { notifications.Add(paths); reasons.Add(reason); };
            Set("start", "0");
            Set("source", "5", Data);
            Session.Run();
            FinishRun();
            Assert.AreEqual(1, notifications.Count);
            CollectionAssert.AreEquivalent(new[] { Main, Data }, notifications[0]);
            Assert.IsNotEmpty(reasons[0]);
            Assert.IsFalse(Session.HasChanges);
            Session.Run();
            FinishRun();
            Set("end", "count");
            Assert.IsTrue(Session.Save(Main));
            Session.Run();
            FinishRun();
            Assert.AreEqual(1, notifications.Count);
            Set("body", "changed", Extra);
            Assert.IsTrue(Session.CloseFile(Extra));
            Assert.AreEqual(2, notifications.Count);
            CollectionAssert.AreEqual(new[] { Extra }, notifications[1]);
            Assert.AreNotEqual(reasons[0], reasons[1]);
            Assert.IsTrue(Session.Undo(Extra));
            Assert.AreEqual("[]", Session.Text(Extra));
        }

        [Test]
        public void T05_SingleFileSaveNeverStagesOtherDirtyDocuments()
        {
            Session.Editing = true;
            Set("body", "A", Extra);
            Set("body", "B", Other);
            Assert.IsTrue(Session.Save(Extra));
            Assert.IsFalse(Session.Dirty(Extra));
            Assert.IsTrue(Session.Dirty(Other));
            using (var other = new IdeSession(Template(), new CLanguageBackend(), Store))
            {
                Assert.AreEqual("[A]", other.Text(Extra));
                Assert.AreEqual("[]", other.Text(Other));
                other.Editing = true;
                Assert.IsTrue(other.Edit(Extra, 1, 1, "C"));
                Assert.IsTrue(other.Save());
            }
            Assert.IsFalse(Session.Save());
            Assert.IsFalse(Session.Close());
            Assert.IsTrue(Session.Dirty(Other));
            Assert.AreEqual("[B]", Session.Text(Other));
            Assert.AreEqual("C", Store.Load(Template().Key).Values[Extra + "|body"]);
        }

        [Test]
        public void A03_StorageFailureBlocksRunResetAndCloseUntilRetry()
        {
            var storage = new InterceptingStore { Fail = true };
            OpenSession(store: storage);
            Session.Editing = true;
            Set("start", "0");
            var changed = Session.Text(Main);
            int saved = 0;
            Session.AutoSaved += (_, __) => saved++;
            Session.Run();
            Assert.IsFalse(Session.IsRunning);
            Assert.AreEqual(0, Compiler.CompilationCount);
            Assert.IsFalse(Session.ResetProject());
            Assert.IsFalse(Session.Close());
            Assert.AreEqual(changed, Session.Text(Main));
            Assert.IsTrue(Session.Dirty(Main));
            Assert.AreEqual(1, Session.UndoCount(Main));
            Assert.AreEqual(0, saved);
            storage.Fail = false;
            Assert.IsTrue(Session.Close());
            Assert.AreEqual(1, saved);
            Session.Reopen();
            Assert.IsFalse(Session.HasChanges);
            Assert.AreEqual(changed, Session.Text(Main));
        }

        [Test]
        public void A03_EditsDuringSaveStayDirtyAndDoNotChangeCapturedRun()
        {
            var storage = new InterceptingStore();
            OpenSession(store: storage);
            Session.Editing = true;
            Set("start", "0");
            bool edited = false;
            storage.BeforeCommit = () =>
            {
                var part = Find("end");
                edited = Session.Edit(Main, part.Start, part.Length, "count");
            };
            Session.Run();
            FinishRun();
            Assert.IsTrue(edited);
            Assert.IsTrue(Session.Dirty(Main));
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, Session.Marks);
            storage.BeforeCommit = null;
            Session.Run();
            FinishRun();
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, Session.Marks);
            Assert.IsFalse(Session.HasChanges);
        }

        [Test]
        public void A03_CloseCannotSilentlyDropAnEditAcceptedDuringCommit()
        {
            var storage = new InterceptingStore();
            OpenSession(store: storage);
            Session.Editing = true;
            Set("body", "A", Extra);
            bool accepted = false;
            storage.BeforeCommit = () => accepted = Session.Edit(Extra, 1, 1, "B");
            bool closed = Session.Close();
            storage.BeforeCommit = null;
            if (closed) Session.Reopen();
            Assert.AreEqual(accepted ? "[B]" : "[A]", Session.Text(Extra));
            if (accepted && !closed) Assert.IsTrue(Session.Dirty(Extra));
        }

        [Test]
        public void A03_OldRegionIdIsRejectedInsteadOfBeingAppliedByOffset()
        {
            Session.Editing = true;
            Set("body", "old", Extra);
            Assert.IsTrue(Session.Save());
            var replacement = Template();
            var file = replacement.Documents.Find(f => f.Path == Extra);
            file.Parts[1] = new Piece("", "different", EditKind.Block);
            using (var backend = new CLanguageBackend())
                Assert.Throws<InvalidOperationException>(() => new IdeSession(replacement, backend, Store));
            Assert.AreEqual("old", Store.Load(replacement.Key).Values[Extra + "|body"]);
        }

        [Test]
        public void A03_ProjectReplacementRejectsReentrantEditsAndNestedSaves()
        {
            var storage = new InterceptingStore();
            OpenSession(store: storage);
            Session.Editing = true;
            Set("body", "old", Extra);
            Assert.IsTrue(Session.Save());
            bool edited = true, nested = true;
            storage.BeforeCommit = () =>
            {
                edited = Session.Edit(Extra, 1, 3, "new");
                nested = Session.Save();
            };
            Assert.IsTrue(Session.ResetProject());
            Assert.IsFalse(edited);
            Assert.IsFalse(nested);
            Assert.AreEqual("[]", Session.Text(Extra));
        }

        [TestCase("../escape.c")]
        [TestCase("/root.c")]
        [TestCase("src//bad.c")]
        [TestCase("src/MAIN.c")]
        [TestCase("src\\wrong.c")]
        public void UnsafeOrAmbiguousVirtualPathsAreRejected(string path)
        {
            var project = Template();
            project.Documents.Add(new FileSpec(path, new Piece("int x;")));
            using (var backend = new CLanguageBackend())
                Assert.Throws<ArgumentException>(() => new IdeSession(project, backend, Store));
        }
    }
}
