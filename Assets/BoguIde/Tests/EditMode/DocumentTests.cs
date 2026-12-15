/*
 * @Author: your name
 * @Description: 模板权限、逐文件历史、切换语言和随机编辑验收
 * @Date: 2026-12-15 12:00:40
 */
using System;
using System.Diagnostics;
using System.Linq;
using Bogu.Ide.CLanguage;
using Bogu.Ide.Core;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    // 真实样例外加两个不在编译清单中的测试文档。
    public abstract class SessionFixture
    {
        protected const string Main = "src/main.c", Data = "src/stamp.c";
        protected const string Extra = "notes/extra.c", Other = "notes/other.c";
        protected IdeSession Session;
        protected CLanguageBackend Compiler;
        protected MemoryDraftStore Store;
        protected double Time;

        protected static ProjectSpec Template()
        {
            var spec = DemoProject.Create();
            foreach (var file in new[] { Extra, Other })
                spec.Documents.Add(new FileSpec(file, new Piece("["), new Piece("", "body", EditKind.Block), new Piece("]")));
            return spec;
        }

        [SetUp]
        public void Open()
        {
            Time = 0;
            Store = new MemoryDraftStore();
            OpenSession();
        }

        protected void OpenSession(ProjectSpec project = null, IDraftStore store = null, ISubmissionGateway gateway = null)
        {
            Session?.Dispose();
            Compiler = new CLanguageBackend();
            Session = new IdeSession(project ?? Template(), Compiler, store ?? Store, gateway, () => Time);
        }

        [TearDown]
        public void Release()
        {
            Session?.Dispose();
            Session = null;
        }

        protected Region Find(string id, string file = Main)
        {
            int size = Session.Text(file).Length;
            for (int offset = 0; offset <= size; ++offset)
            {
                var part = Session.At(file, offset);
                if (part?.Id == id) return part;
            }
            throw new AssertionException($"Missing region {file}/{id}");
        }

        protected void Set(string id, string text, string file = Main)
        {
            Region part = Find(id, file);
            Assert.IsTrue(Session.Edit(file, part.Start, part.Length, text, EditAction.Replace), Session.Message);
        }

        protected void Until(Func<bool> ready)
        {
            for (int i = 0; i < 4096 && !ready(); i++)
                Session.Advance(.05);
            Assert.IsTrue(ready(), $"{Session.Status}\n{Session.Message}\n{Session.ConsoleText}");
        }

        protected void FinishRun()
        {
            Until(() => !Session.IsRunning);
            Assert.IsFalse(Session.Diagnostics.Any(d => !d.Warning), Session.ConsoleText);
        }
    }

    public sealed class DocumentTests : SessionFixture
    {
        [Test]
        public void T02_AllPermissionsRejectInvalidEditsWithoutPollutingUndo()
        {
            string original = Session.Text(Main);
            var start = Find("start");
            Assert.IsFalse(Session.Edit(Main, start.Start, start.Length, "0"));
            Session.Editing = true;
            Assert.IsFalse(Session.Edit(Main, 0, 1, ""));
            Assert.IsFalse(Session.Edit("README.md", 0, 0, "edit"));
            Assert.IsFalse(Session.Edit(Main, start.Start, 1, "0", secondary: true));
            Assert.IsFalse(Session.Edit(Main, start.Start - 1, 2, "0", EditAction.Paste));
            Assert.IsFalse(Session.Edit(Main, start.Start, 2, ""));
            Assert.IsFalse(Session.Edit(Main, start.Start, 1, "0\r\n1"));
            var line = Find("count");
            Assert.IsFalse(Session.Edit(Main, line.Start, line.Length + 1, ""));
            Assert.IsFalse(Session.Edit(Main, line.Start, 0, "\n"));
            var choice = Find("comparison");
            Assert.IsFalse(Session.Edit(Main, choice.Start, 0, "="));
            Assert.IsFalse(Session.Edit(Main, choice.Start, choice.Length, "&&"));
            Assert.IsFalse(Session.Edit(Main, -1, 0, "bad"));
            Assert.IsFalse(Session.Edit(Main, int.MaxValue, 1, "bad"));
            Assert.IsFalse(Session.Edit(Main, 0, int.MaxValue, "bad"));
            Assert.AreEqual(original, Session.Text(Main));
            Assert.AreEqual(0, Session.UndoCount(Main));
            Assert.IsFalse(Session.HasChanges);

            int previous = Session.Revision;
            Set("comparison", "<=");
            Assert.IsFalse(Session.Edit(Main, start.Start, 1, "2", expectedRevision: previous));
            Set("count", "const int count = 7;");
            Set("start", "0");
            Set("setup", "int a=0;\r\n++a;");
            StringAssert.Contains("int a=0;\n++a;", Session.Text(Main));
            StringAssert.Contains("for (int i = 0; i <= count - 1;", Session.Text(Main));
            Set("setup", "");
            Assert.AreEqual(0, Find("setup").Length);
            Set("setup", "int b=3;");
            Assert.AreEqual(6, Session.UndoCount(Main));
            for (int i = 0; i < 6; ++i) Assert.IsTrue(Session.Undo(Main));
            Assert.AreEqual(original, Session.Text(Main));
            Assert.IsFalse(Session.Dirty(Main));
        }

        [Test]
        public void T03_TypingBackspacePasteAndClockBoundaries()
        {
            Session.Editing = true;
            Assert.IsTrue(Session.Edit(Extra, 1, 0, "a"));
            Time = .7;
            Assert.IsTrue(Session.Edit(Extra, 2, 0, "b"));
            Time = 1.8;
            Assert.IsTrue(Session.Edit(Extra, 3, 0, "c"));
            Session.BreakUndoGroup(Extra);
            Assert.IsTrue(Session.Edit(Extra, 4, 0, "d"));
            Assert.IsTrue(Session.Edit(Extra, 5, 0, "e", EditAction.Paste));
            Assert.IsTrue(Session.Edit(Extra, 5, 1, "", EditAction.Backspace));
            Assert.IsTrue(Session.Edit(Extra, 4, 1, "", EditAction.Backspace));
            foreach (var text in new[] { "[abcde]", "[abcd]", "[abc]", "[ab]", "[]" })
            {
                Assert.IsTrue(Session.Undo(Extra));
                Assert.AreEqual(text, Session.Text(Extra));
            }
            Assert.IsFalse(Session.Undo(Extra));
            Assert.IsTrue(Session.Redo(Extra));
            Assert.IsTrue(Session.Edit(Extra, 3, 0, "y"));
            Assert.IsFalse(Session.Redo(Extra));
        }

        [Test]
        public void T03_EachFileKeepsOneHundredChangesAcrossSaveRunAndTabClose()
        {
            Session.Editing = true;
            for (int i = 0; i < 101; i++)
            {
                Set("body", "a" + i, Extra);
                Set("body", "b" + i, Other);
            }
            Assert.IsTrue(Session.Save(Extra));
            Assert.IsTrue(Session.Dirty(Other));
            Session.Run();
            FinishRun();
            Assert.IsTrue(Session.CloseFile(Other));
            Assert.AreEqual(100, Session.UndoCount(Extra));
            Assert.AreEqual(100, Session.UndoCount(Other));
            for (int i = 0; i < 100; i++) Assert.IsTrue(Session.Undo(Extra));
            Assert.AreEqual("[a0]", Session.Text(Extra));
            Assert.AreEqual("[b100]", Session.Text(Other));
            for (int i = 0; i < 100; i++) Assert.IsTrue(Session.Undo(Other));
            Assert.AreEqual("[b0]", Session.Text(Other));
            Assert.IsFalse(Session.Undo(Other));
            Assert.IsFalse(Session.Undo(Extra));
            Set("body", "new", Extra);
            Assert.IsFalse(Session.Redo(Extra));
            Assert.IsTrue(Session.Redo(Other));
        }

        [Test]
        public void T13_LanguageOnlyChangesTemplateProjection()
        {
            int notifications = 0;
            Session.AutoSaved += (_, __) => notifications++;
            Session.Editing = true;
            const string user = "// 玩家\t<a> & \"β\"\nint n=1;";
            Set("setup", user);
            string original = Session.Text(Main);
            var before = Find("comparison");
            Session.English = true;
            StringAssert.Contains(user, Session.Text(Main));
            StringAssert.Contains("Stamp each record once.", Session.Text(Main));
            Assert.AreNotEqual(before.Start, Find("comparison").Start);
            Assert.IsTrue(Session.HasChanges);
            Assert.AreEqual(1, Session.UndoCount(Main));
            Assert.IsTrue(Session.Save());
            Session.English = false;
            Assert.AreEqual(original, Session.Text(Main));
            Assert.IsFalse(Session.HasChanges);
            Assert.AreEqual(0, notifications);
            Assert.IsTrue(Session.Undo(Main));
            StringAssert.DoesNotContain(user, Session.Text(Main));
            Assert.IsTrue(Session.HasChanges);
        }

        [Test, Category("Stress")]
        public void T02_TenThousandEditsMatchAnIndependentStringModel()
        {
            Session.Editing = true;
            var random = new Random(190871);
            var alphabet = new[] { "x", "修", "复", "⬡", "\n", "\t", "<b>", " ", "12" };
            var model = "";
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < 10000; ++i)
            {
                int at = random.Next(model.Length + 1);
                int remove = random.Next(Math.Min(7, model.Length - at) + 1);
                var add = alphabet[random.Next(alphabet.Length)];
                if (model.Substring(at, remove) == add) add += "!";
                Assert.IsTrue(Session.Edit(Extra, 1 + at, remove, add, EditAction.Paste), "Edit " + i);
                model = model.Remove(at, remove).Insert(at, add);
                if (i % 8 == 0)
                {
                    Assert.IsFalse(Session.Edit(Extra, 0, 2, "paste", EditAction.Paste));
                    Assert.IsTrue(Session.Undo(Extra));
                    Assert.IsTrue(Session.Redo(Extra));
                }
                Assert.AreEqual("[" + model + "]", Session.Text(Extra), "Edit " + i);
                Assert.Less(timer.Elapsed.TotalSeconds, 30);
            }
            Assert.AreEqual(100, Session.UndoCount(Extra));
            TestContext.WriteLine($"Validated 10000 edits and 1250 rejected pastes in {timer.ElapsedMilliseconds} ms.");
        }
    }
}
