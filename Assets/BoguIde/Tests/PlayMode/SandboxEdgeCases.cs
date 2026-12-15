/*
 * @Author: your name
 * @Description: 空输入、选区焦点、Markdown 折叠与真实损坏草稿的窗口操作
 * @Date: 2026-12-15 12:22:00
 */
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Bogu.Ide.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace Bogu.Ide.Tests.Play
{
    public sealed partial class SandboxInteractions
    {
        [UnityTest]
        public IEnumerator T12_MinimizeCannotResumeAManuallyPausedRun()
        {
            Click(775, 53);
            yield return Until(() => Session.MarkedCount == 1);
            Assert.IsTrue(Session.IsRunning);
            Click(775, 53);
            Assert.IsTrue(Session.IsPaused);
            long run = Session.RunId;
            string output = Session.ConsoleText;
            Click(846, 18);
            yield return null;
            Assert.IsTrue(Session.IsMinimized);
            Click(480, 270);
            yield return null;
            Assert.IsFalse(Session.IsMinimized);
            Assert.IsTrue(Session.IsPaused);
            Assert.AreEqual(run, Session.RunId);
            Assert.AreEqual(output, Session.ConsoleText);
            AssertMarks(1);
            Click(775, 53);
            Assert.IsFalse(Session.IsPaused);
            yield return Until(() => !Session.IsRunning);
            Assert.AreEqual(run, Session.RunId);
            AssertMarks(1, 2, 3);
        }

        [UnityTest]
        public IEnumerator T17_HiddenEditorAndConsoleFocusKeepSourceHistoryIntact()
        {
            Click(721, 53);
            string original = Session.Text(Main);
            ClickLoopToken(clicks: 2);
            Type("0");
            string changed = Session.Text(Main);
            Assert.AreNotEqual(original, changed);
            Click(630, 370, 2);
            yield return null;
            Assert.AreEqual("Terminal", view.FullScreen);
            Assert.IsFalse(view.source.gameObject.activeInHierarchy);
            // 局部按键可以由窗口消费或忽略，但都不得写入被盖住的编辑器。
            view.HandleKey(new Event { type = EventType.KeyDown, character = '7' });
            Assert.AreEqual(changed, Session.Text(Main));
            view.HandleKey(new Event { type = EventType.KeyDown, keyCode = KeyCode.Backspace });
            Assert.AreEqual(changed, Session.Text(Main));
            Key(KeyCode.Escape);
            yield return null;
            Click(380, 370);
            yield return null;
            Click(view.terminal.X + 42, view.terminal.Y + 20);
            Assert.AreEqual("Console", view.FocusName);
            view.HandleKey(new Event { type = EventType.KeyDown, keyCode = KeyCode.Z, modifiers = EventModifiers.Control });
            Assert.AreEqual(changed, Session.Text(Main));
            Assert.AreEqual(1, Session.UndoCount(Main));
            ClickLoopToken();
            Key(KeyCode.Z, EventModifiers.Control);
            Assert.AreEqual(original, Session.Text(Main));
            Click(view.terminal.X + 42, view.terminal.Y + 20);
            Assert.AreEqual("Console", view.FocusName);
            view.HandleKey(new Event { type = EventType.KeyDown, keyCode = KeyCode.Y, modifiers = EventModifiers.Control });
            Assert.AreEqual(original, Session.Text(Main));
            ClickLoopToken();
            Key(KeyCode.Y, EventModifiers.Control);
            Assert.AreEqual(changed, Session.Text(Main));
        }

        [UnityTest]
        public IEnumerator CustomIntegerInputHonorsBothSignedProjectLimits()
        {
            Assert.IsTrue(host.RequestClose());
            var project = new ProjectSpec {
                Id = "integer-input", DefaultFile = Main, Sources = new[] { Main },
                MinInput = int.MinValue, MaxInput = int.MaxValue
            };
            project.Documents.Add(new FileSpec(Main, new Piece("int main(void) { return 0; }")));
            host.Open(project, new MemoryDraftStore());
            yield return null;
            foreach (int value in new[] { int.MinValue, int.MaxValue })
            {
                long previous = Session.RunId;
                Click(454, 370);
                yield return null;
                Click(338, 455);
                Type(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Key(KeyCode.Return);
                yield return Until(() => !Session.IsRunning);
                Assert.AreEqual(previous + 1, Session.RunId);
                Assert.AreEqual(value, Session.RunInput);
                Assert.AreEqual(0, Session.LastResult.ExitCode);
            }
        }

        [UnityTest]
        public IEnumerator EmptyCustomInputCannotSilentlyReuseThePreviousPublicBatch()
        {
            Click(454, 370);
            yield return null;
            Click(401, 426);
            Assert.AreEqual(6, Session.BatchSize);
            Click(338, 455);
            Key(KeyCode.Return);
            yield return null;
            Assert.AreEqual(0, Session.RunId);
            Assert.IsFalse(Session.IsRunning);
            Assert.IsNotEmpty(Session.Message);
            Assert.IsTrue(view.terminal.gameObject.activeInHierarchy);
            Click(354, 482);
            yield return null;
            Assert.AreEqual(0, Session.RunId);
            Click(338, 455);
            Type("4");
            Key(KeyCode.Return);
            yield return Until(() => !Session.IsRunning);
            Assert.AreEqual(4, Session.RunInput);
            AssertMarks(1, 2);
        }

        [UnityTest]
        public IEnumerator T09_ContextMenuUsesConsoleSelectionEvenIfSourceHadFocus()
        {
            Session.EventInterval = 0;
            Click(775, 53);
            yield return Until(() => !Session.IsRunning);
            Click(380, 370);
            yield return null;
            ClickLabel(view.terminal, "exit code 0");
            Key(KeyCode.A, EventModifiers.Control);
            string history = Session.ConsoleText;
            Assert.IsNotEmpty(history);
            Assert.AreEqual(history, view.SelectedText);
            Click(721, 53);
            ClickLoopToken(clicks: 2);
            Assert.AreEqual("1", view.SelectedText);
            Click(view.terminal.X + 36, view.terminal.Y + 28, button: PointerEventData.InputButton.Right);
            StringAssert.Contains("复制所选", Visible(view.overlay));
            Assert.AreEqual("Console", view.FocusName);
            Assert.AreEqual(history, view.SelectedText);
            // 核对右键菜单的真实复制来源，不触碰系统剪贴板。
            Key(KeyCode.Escape);
            Click(810, 370);
            Assert.IsEmpty(Session.ConsoleText);
            Assert.IsEmpty(view.SelectedText);
        }

        [UnityTest]
        public IEnumerator T17_ReorderTabsAndOpenTreeSelectionOnTheRight()
        {
            Drag(280, 53, 425, 53);
            Assert.AreEqual(Main, view.PrimaryPath);
            Click(280, 53);
            Assert.AreEqual("include/stamp.h", view.PrimaryPath);
            Click(162, 168);
            Assert.AreEqual("src/stamp.c", view.PrimaryPath);
            Key(KeyCode.Return, EventModifiers.Control);
            yield return null;
            Assert.AreEqual("src/stamp.c", view.SecondaryPath);
            Click(162, 140);
            Assert.AreEqual(Main, view.PrimaryPath);
            Assert.AreEqual("src/stamp.c", view.SecondaryPath);
            Key(KeyCode.Return, EventModifiers.Control);
            Assert.AreEqual(Main, view.SecondaryPath);
            Key(KeyCode.Tab, EventModifiers.Control);
            Assert.AreEqual("src/stamp.c", view.SecondaryPath);
            Assert.AreEqual(Main, view.PrimaryPath);
            Key(KeyCode.W, EventModifiers.Control);
            Assert.AreEqual(Main, view.SecondaryPath);
            Key(KeyCode.W, EventModifiers.Control);
            Assert.IsFalse(view.reference.gameObject.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator ReadmeRendersRichContentAndNavigatesWithoutEditing()
        {
            Assert.IsTrue(host.RequestClose());
            var project = DemoProject.Create();
            project.Documents.RemoveAll(d => d.Path == "README.md");
            string figure = view.figures.First(texture => texture).name;
            const string fence = "\u0060\u0060\u0060";
            string markdown = "# Field notes\n**Bound** *index* [Open source](src/main.c)\n" +
                "| Input | Output |\n" + fence + "flow\nRead -> Write\n" + fence + "\n" +
                fence + "c\nint flag = 7;\n" + fence + "\n![Figure](" + figure + ")\n";
            project.Documents.Add(new FileSpec("README.md", new Piece(markdown)));
            host.Open(project, new MemoryDraftStore());
            yield return null;
            Click(560, 53);
            string content = Visible(view.source);
            foreach (string expected in new[] { "Field notes", "Bound", "index", "Input", "Output", "Read", "Write", "flag" })
                StringAssert.Contains(expected, content);
            var rows = view.source.rows.Where(row => row.gameObject.activeInHierarchy).ToArray();
            Assert.IsTrue(rows.Any(row => row.runs.Any(run => run.bold && run.text == "Bound")));
            Assert.IsTrue(rows.Any(row => row.runs.Any(run => run.italic && run.text == "index")));
            Assert.IsTrue(rows.Any(row => row.figure && row.figure.gameObject.activeInHierarchy &&
                row.figure.texture.name == figure));
            Click(view.source.X + 12, view.source.Y + 22);
            StringAssert.DoesNotContain("Open source", Visible(view.source));
            Click(view.source.X + 12, view.source.Y + 22);
            ClickLabel(view.source, "Open source");
            Assert.AreEqual(Main, view.PrimaryPath);
            Assert.AreEqual(markdown, Session.Text("README.md"));
            Assert.IsFalse(Session.HasChanges);
        }

        [UnityTest]
        public IEnumerator A03_CorruptDraftRecoveryRequiresAnExplicitSecondClick()
        {
            string folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(".harness", "tmp", "qa",
                "play-draft-" + Guid.NewGuid().ToString("N")));
            try
            {
                Assert.IsTrue(host.RequestClose());
                var project = DemoProject.Create();
                var store = new FileDraftStore(folder);
                var old = new Draft { Revision = 1 };
                old.Values[Main + "|start"] = "0";
                store.Commit(project.Key, 0, old);
                store.Commit(project.Key, 1, new Draft { Revision = 2 });
                string file = Directory.GetFiles(folder, "*.draft").Single();
                byte[] corrupt = { 1, 2, 3 };
                File.WriteAllBytes(file, corrupt);
                host.Open(project, store);
                yield return null;
                Assert.IsTrue(Session.IsClosed && Session.CanRecoverDraft);
                ClickLabel(view.launcher, "恢复上份备份");
                ClickLabel(view.launcher, "取消");
                Assert.IsTrue(Session.IsClosed);
                CollectionAssert.AreEqual(corrupt, File.ReadAllBytes(file));
                ClickLabel(view.launcher, "恢复上份备份");
                ClickLabel(view.launcher, "确认恢复");
                yield return null;
                Assert.IsFalse(Session.IsClosed || Session.LoadFailed);
                StringAssert.Contains("int i = 0;", Session.Text(Main));
                StringAssert.Contains("int i = 0", Visible(view.source));
                CollectionAssert.AreEqual(corrupt, File.ReadAllBytes(Directory.GetFiles(folder, "*.damaged.*").Single()));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}
