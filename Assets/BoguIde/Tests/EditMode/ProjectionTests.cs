/*
 * @Author: your name
 * @Description: 语言投影、保存基线和运行版本之间的差异与关闭清理回归
 * @Date: 2026-12-15 12:12:25
 */
using System.Linq;
using Bogu.Ide.CLanguage;
using Bogu.Ide.Entry;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class ProjectionTests : SessionFixture
    {
        [Test]
        public void T13_SavedDifferenceAndUnsavedMarkerHaveSeparateBaselines()
        {
            Session.Editing = true;
            string before = Session.Text(Main);
            Assert.IsEmpty(Session.ChangedRegions(Main));
            Set("start", "0");
            Set("comparison", "<=");
            Assert.IsTrue(Session.Save(Main));
            Assert.IsFalse(Session.Dirty(Main));
            var changed = Session.ChangedRegions(Main).ToArray();
            CollectionAssert.AreEqual(new[] { "start", "comparison" }, changed.Select(c => c.Id));
            Assert.AreEqual("0", Session.Text(Main).Substring(changed[0].Start, changed[0].Length));
            Session.English = true;
            var projected = Session.ChangedRegions(Main).ToArray();
            Assert.AreNotEqual(changed[0].Start, projected[0].Start);
            Assert.AreEqual("<=", Session.Text(Main).Substring(projected[1].Start, projected[1].Length));
            Assert.IsFalse(Session.Dirty(Main));
            Session.English = false;
            Assert.IsTrue(Session.Undo(Main));
            Assert.AreEqual("start", Session.ChangedRegions(Main).Single().Id);
            Assert.IsTrue(Session.Undo(Main));
            Assert.IsEmpty(Session.ChangedRegions(Main));
            Assert.AreEqual(before, Session.Text(Main));
            Assert.IsTrue(Session.Dirty(Main));
        }

        [Test]
        public void T13_T14_LanguageChangesDoNotCreateAStaleVersion()
        {
            var project = Template();
            using (var gateway = new ArchiveSubmission(project, new CLanguageBackend(), Store, true))
            {
                OpenSession(project, gateway: gateway);
                Session.Editing = true;
                Set("start", "0");
                Set("end", "count");
                Assert.IsTrue(Session.Save());
                int saves = 0;
                Session.AutoSaved += (_, __) => ++saves;
                Session.ToggleBreakpoint(Main, 8);
                Session.Run();
                string captured = Session.SnapshotText(Main);
                Session.Submit();
                Session.English = true;
                Assert.AreNotEqual(captured, Session.Text(Main));
                Assert.IsFalse(Session.SnapshotChanged);
                Until(() => !Session.Submitting && Session.IsPaused);
                Assert.AreEqual(8, Session.ExecutionLine);
                Assert.AreEqual(captured, Session.SnapshotText(Main));
                Assert.IsFalse(Session.CanRestorePassed);
                Assert.AreEqual(1, Store.Load("pass:" + project.Key).Revision);
                Assert.AreEqual(0, saves);
                Assert.IsFalse(Session.HasChanges);
                Set("start", "1");
                Assert.IsTrue(Session.SnapshotChanged);
                Assert.IsTrue(Session.Undo(Main));
                Assert.IsFalse(Session.SnapshotChanged);
                Assert.IsFalse(Session.HasChanges);
            }
        }

        [Test]
        public void T06_CommentsAndStringsCannotBindAKeyEventBreakpoint()
        {
            Session.Editing = true;
            Set("setup", "// stamp(1);\nchar* example=\"stamp(2)\";\n/*\n stamp(3);\n*/");
            for (int line = 5; line <= 9; ++line) Session.ToggleBreakpoint(Main, line);
            Assert.IsEmpty(Session.Breakpoints);
            Session.ToggleBreakpoint(Main, 12);
            Assert.IsTrue(Session.HasBreakpoint(Main, 12));
        }

        [Test]
        public void T15_SubmissionCompilerCacheIsReleasedOnClose()
        {
            var project = Template();
            var compiler = new CLanguageBackend();
            using (var gateway = new ArchiveSubmission(project, compiler, Store, true))
            {
                OpenSession(project, gateway: gateway);
                Session.Submit();
                Until(() => !Session.Submitting);
                Assert.AreEqual(1, compiler.CompilationCount);
                Assert.IsTrue(Session.Close());
                Session.Reopen();
                Session.Submit();
                Until(() => !Session.Submitting);
                Assert.AreEqual(2, compiler.CompilationCount);
            }
        }

        [Test]
        public void T15_ReopeningAClosedWindowCannotReuseThePreviousCompilerImage()
        {
            Session.Run();
            FinishRun();
            Assert.AreEqual(1, Compiler.CompilationCount);
            Session.Run();
            FinishRun();
            Assert.AreEqual(1, Compiler.CompilationCount);
            Assert.IsTrue(Session.Close());
            Session.Reopen();
            Session.Run();
            FinishRun();
            Assert.AreEqual(2, Compiler.CompilationCount);
        }
    }
}
