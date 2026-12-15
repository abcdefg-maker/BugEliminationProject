/*
 * @Author: your name
 * @Description: 跨文件腾出空间后，单独补存与回退也必须满足完整草稿及活动项目上限
 * @Date: 2026-12-15 12:24:30
 */
using Bogu.Ide.Core;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class CapacityTests : SessionFixture
    {
        private const string Program = "int main(void) { return 0; }\n";
        private const string A = "/*A*/", B = "/*B*/";

        private ProjectSpec Limited(bool single = false)
        {
            var project = new ProjectSpec {
                Id = "qa-limits", DefaultFile = Main, Sources = new[] { Main }, StartEditing = true,
                MaxProjectChars = single ? 128 : Program.Length + A.Length,
                MaxFileChars = single ? Program.Length + A.Length + 1 : 128
            };
            var first = new Piece(A, "a", EditKind.Block);
            var next = new Piece("", "b", EditKind.Block);
            if (single)
                project.Documents.Add(new FileSpec(Main, new Piece(Program), first, new Piece("\n"), next));
            else
            {
                project.Documents.Add(new FileSpec(Main, new Piece(Program), first));
                project.Documents.Add(new FileSpec(Extra, next));
            }
            OpenSession(project);
            return project;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void A03_RejectPartialPersistenceThatWouldLeaveAnUnreadableDraft(bool closingTab)
        {
            var project = Limited();
            Set("a", "");
            Set("b", B, Extra);
            Assert.IsFalse(closingTab ? Session.CloseFile(Extra) : Session.Save(Extra));
            Assert.IsTrue(Session.Dirty(Main) && Session.Dirty(Extra));
            Assert.AreEqual(0, Store.Load(project.Key).Revision);
            Assert.IsTrue(Session.Save());
            Assert.IsTrue(Session.Close());
            Session.Reopen();
            Assert.IsFalse(Session.LoadFailed);
            Assert.AreEqual(Program, Session.Text(Main));
            Assert.AreEqual(B, Session.Text(Extra));
        }

        [TestCase("Undo")]
        [TestCase("ResetFile")]
        [TestCase("ResetRegion")]
        public void ProjectLimitCannotBeBypassedByUndoOrReset(string action)
        {
            Limited();
            Set("a", "");
            Set("b", B, Extra);
            bool Restore() => action == "Undo" ? Session.Undo(Main) :
                action == "ResetFile" ? Session.ResetFile(Main) : Session.ResetRegion(Main, Program.Length);
            Assert.IsFalse(Restore());
            Assert.AreEqual(1, Session.UndoCount(Main));
            Assert.AreEqual(Program, Session.Text(Main));
            Assert.AreEqual(B, Session.Text(Extra));
            Assert.IsTrue(Session.Undo(Extra));
            Assert.IsTrue(Restore());
            Assert.AreEqual(Program + A, Session.Text(Main));
        }

        [Test]
        public void FailedRedoSurvivesUntilAnotherFileReleasesSpace()
        {
            Limited();
            Set("a", "");
            Set("b", B, Extra);
            Assert.IsTrue(Session.Undo(Extra));
            Assert.IsTrue(Session.Undo(Main));
            Assert.IsFalse(Session.Redo(Extra));
            Assert.AreEqual("", Session.Text(Extra));
            Assert.IsTrue(Session.Redo(Main));
            Assert.IsTrue(Session.Redo(Extra));
            Assert.AreEqual(B, Session.Text(Extra));
        }

        [Test]
        public void T04_ResettingPartOfAFileCannotExceedItsIndividualLimit()
        {
            Limited(true);
            Set("a", "");
            Set("b", B);
            Assert.IsFalse(Session.ResetRegion(Main, Program.Length));
            Assert.AreEqual(Program + "\n" + B, Session.Text(Main));
            Assert.AreEqual(2, Session.UndoCount(Main));
            Assert.IsTrue(Session.Undo(Main));
            Assert.IsTrue(Session.ResetRegion(Main, Program.Length));
            Assert.AreEqual(Program + A + "\n", Session.Text(Main));
        }
    }
}
