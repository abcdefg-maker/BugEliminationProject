/*
 * @Author: your name
 * @Description: 从真实工作区执行演示项目，检查运行快照、断点、动态输入及窗口生命周期
 * @Date: 2026-12-15 12:04:20
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;
using Bogu.Ide.Core;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class SessionTests : SessionFixture
    {
        [TestCase(1)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(13)]
        public void T01_DemoDependsOnBothBoundariesAndSelectedInput(int count)
        {
            Session.BatchSize = count;
            Session.Run();
            FinishRun();
            CollectionAssert.AreEqual(Enumerable.Range(1, Math.Max(0, count - 2)), Session.Marks);
            Session.Editing = true;
            Set("start", "0");
            Set("end", "count");
            Session.Run();
            FinishRun();
            CollectionAssert.AreEqual(Enumerable.Range(0, count), Session.Marks);
            // 改成另一种合法写法，防止只比较某个固定答案。
            Set("start", "1");
            Set("comparison", "<=");
            Set("index", "i - 1");
            Session.Run();
            FinishRun();
            CollectionAssert.AreEqual(Enumerable.Range(0, count), Session.Marks);
            Assert.IsFalse(Session.CanSubmit);
        }

        [Test]
        public void A02_NoGraphicsNoValidatorStillExecutesTheSelectedProgram()
        {
            var project = new ProjectSpec
            {
                Id = "headless", DefaultFile = "main.c", Sources = new[] { "main.c" },
                RequireRunBeforeEdit = true, AllowCustom = false
            };
            project.Documents.Add(new FileSpec("main.c", new Piece("#include <stdio.h>\nint main(void){printf(\"%d\","),
                new Piece("7", "value", EditKind.Expression), new Piece(");return 0;}")));
            OpenSession(project);
            Assert.IsFalse(Session.HasGraphics);
            Assert.IsFalse(Session.CanSubmit);
            Session.Editing = true;
            Assert.IsFalse(Session.Editing);
            Session.BatchSize = 6;
            Session.Run();
            Assert.IsFalse(Session.IsRunning);
            Assert.IsNotEmpty(Session.Message);
            Assert.AreEqual(0, Compiler.CompilationCount);
            Session.BatchSize = 5;
            Session.Run();
            FinishRun();
            Assert.AreEqual("7", Session.LastResult.Output);
            Session.Editing = true;
            Set("value", "3*6", "main.c");
            Session.Run();
            FinishRun();
            Assert.AreEqual("18", Session.LastResult.Output);
        }

        [Test]
        public void T06_RunningDraftChangesRebindOnlyTheNextRun()
        {
            Session.ToggleBreakpoint(Main, 8);
            string original = Session.Text(Main);
            Session.Run();
            long first = Session.RunId;
            Session.Editing = true;
            Set("setup", "// one\n// two\n");
            Until(() => Session.IsPaused);
            Assert.IsTrue(Session.SnapshotChanged);
            Assert.AreEqual(original, Session.SnapshotText(Main));
            Assert.AreEqual(8, Session.ExecutionLine);
            Assert.AreEqual(0, Session.MarkedCount);
            Assert.AreEqual("1", Session.Variables["i"]);
            Assert.IsTrue(Session.HasBreakpoint(Main, 10));
            Assert.IsFalse(Session.HasBreakpoint(Main, 8));
            Session.Step();
            Until(() => Session.IsPaused);
            Assert.AreEqual(1, Session.MarkedCount);
            Assert.AreEqual("1", Session.PreviousVariables["i"]);
            Assert.AreEqual("2", Session.Variables["i"]);
            Session.Run();
            Assert.Greater(Session.RunId, first);
            Until(() => Session.IsPaused);
            Assert.IsFalse(Session.SnapshotChanged);
            Assert.AreEqual(Session.Text(Main), Session.SnapshotText(Main));
            Assert.AreEqual(10, Session.ExecutionLine);
            Assert.AreEqual(0, Session.MarkedCount);
        }

        [Test]
        public void T06_ChangeBreakpointsWhileRunningAndStepFromManualPause()
        {
            Session.Run();
            Session.ToggleBreakpoint(Main, 8);
            Until(() => Session.IsPaused || !Session.IsRunning);
            Assert.IsTrue(Session.IsPaused);
            Session.ToggleBreakpoint(Main, 8);
            Session.Continue();
            FinishRun();
            Assert.AreEqual(3, Session.MarkedCount);
            Session.Run();
            Session.Pause();
            Session.Step();
            Until(() => Session.IsPaused || !Session.IsRunning);
            Assert.IsTrue(Session.IsPaused);
            Assert.AreEqual(0, Session.MarkedCount);
        }

        [Test]
        public void T07_InvalidCodeCanBeSavedButOnlyRunningReportsDiagnostics()
        {
            Session.Run();
            FinishRun();
            int count = Compiler.CompilationCount;
            Session.Editing = true;
            Set("count", "const int count = ;");
            Assert.IsTrue(Session.Save());
            Assert.IsEmpty(Session.Diagnostics);
            Assert.AreEqual(count, Compiler.CompilationCount);
            Session.Run();
            Until(() => !Session.IsRunning);
            Assert.IsTrue(Session.Diagnostics.Any(d => !d.Warning && d.File == Main), Session.ConsoleText);
            Assert.AreEqual(0, Session.MarkedCount);
            var error = Session.Diagnostics.First(d => !d.Warning);
            string bilingual = Session.DiagnosticText(error);
            Assert.IsTrue(bilingual.EndsWith("\n" + error.Message, StringComparison.Ordinal));
            StringAssert.Contains(bilingual, Session.ConsoleText);
            Session.English = true;
            Assert.AreEqual(error.Message, Session.DiagnosticText(error));
            string history = Session.ConsoleText;
            StringAssert.Contains(error.Message, history);
            StringAssert.DoesNotContain(bilingual, history);
            Assert.IsNotEmpty(Session.Diagnostics);
            Assert.IsFalse(Session.HasChanges);
            Assert.IsTrue(Session.Undo(Main));
            Assert.IsEmpty(Session.Diagnostics);
            Assert.AreEqual(history, Session.ConsoleText);
            Session.Run();
            FinishRun();
            Assert.AreEqual(3, Session.MarkedCount);
        }

        [Test]
        public void T12_T18_ManualAndBreakpointPausesOutliveMinimization()
        {
            int saves = 0, closed = 0;
            Session.Closed += () => ++closed;
            Session.AutoSaved += (_, __) => ++saves;
            Session.Run();
            Session.Minimize();
            Session.Advance(90);
            Assert.IsTrue(Session.IsRunning);
            Assert.AreEqual(0, Session.MarkedCount);
            Session.Restore();
            Assert.IsFalse(Session.IsPaused);
            Session.Pause();
            Session.Minimize();
            Session.Restore();
            Assert.IsTrue(Session.IsPaused);
            Session.Continue();
            FinishRun();
            Session.ToggleBreakpoint(Main, 8);
            Session.BatchSize = 8;
            Session.Run();
            Until(() => Session.IsPaused);
            Session.Editing = true;
            Set("start", "0");
            string saved = Session.Text(Main);
            Session.Minimize();
            Session.Restore();
            Assert.IsTrue(Session.IsPaused);
            Assert.IsFalse(Session.Close());
            Assert.AreEqual(0, saves);
            Assert.AreEqual(0, closed);
            Assert.IsTrue(Session.IsPaused);
            Assert.AreEqual(8, Session.ExecutionLine);
            Assert.IsTrue(Session.Close(true));
            Assert.AreEqual(1, saves);
            Assert.AreEqual(1, closed);
            Session.Reopen();
            Assert.AreEqual(saved, Session.Text(Main));
            Assert.IsEmpty(Session.ConsoleText);
            Assert.IsEmpty(Session.Breakpoints);
            Assert.IsEmpty(Session.Variables);
            Assert.IsEmpty(Session.Marks);
            Assert.IsEmpty(Session.SnapshotText(Main));
            Assert.AreEqual(0, Session.UndoCount(Main));
            Assert.AreEqual(5, Session.BatchSize);
            Assert.IsFalse(Session.Editing);
        }

        [Test]
        public void SearchRespectsWordCaseAndSourceKindWithoutCompiling()
        {
            Session.Editing = true;
            Set("body", "\n// load_batch()\nint stampExtra;\nint STAMP;\nint stamp;\n", Extra);
            Assert.AreEqual(3, Session.Search("stamp", Extra).Count);
            var exact = Session.Search("stamp", Extra, true, true).Single();
            Assert.AreEqual(5, exact.Line);
            Assert.AreEqual(5, exact.Column);
            Assert.IsFalse(Session.References("load_batch").Any(h => h.Path == Extra || h.Path == "README.md"));
            Assert.AreEqual(Data, Session.Definition("load_batch")?.Path);
            Assert.IsNull(Session.Definition("unknown"));
            Assert.IsEmpty(Session.Diagnostics);
            Assert.AreEqual(0, Compiler.CompilationCount);
        }

        // 等待仅由宿主发起和完成，断言真实运行器执行前后顺序及取消隔离。
        private sealed class DelayExtension : IProjectExtension
        {
            public readonly List<ExecutionEvent> Requests = new List<ExecutionEvent>();
            public readonly List<long> Cancelled = new List<long>();
            public IEnumerable<FunctionSpec> Bind(RunContext context)
            {
                yield return new FunctionSpec
                {
                    Name = "delay", Header = "delay.h", Signature = "int delay(int value)",
                    Mode = CallMode.Async, Invoke = e => { Requests.Add(e); return 0; }, Cancel = Cancelled.Add
                };
            }
        }

        [Test]
        public void T11_OldCallbacksCannotAdvanceAnotherRunAndFrozenCompletionAppliesOnce()
        {
            var extension = new DelayExtension();
            var p = Template();
            p.Extensions.Add(extension);
            p.Events = new[] { "delay" };
            p.Documents.Add(new FileSpec("wait.c", new Piece(
                "#include <stdio.h>\n#include \"delay.h\"\nint main(void){\nint k=delay(8);\nprintf(\"%d\",k);return k;}")));
            p.Sources = new[] { "wait.c" };
            OpenSession(p);
            Session.Run();
            Until(() => Session.IsWaiting);
            var previous = extension.Requests.Single();
            Session.Run();
            Until(() => Session.IsWaiting);
            CollectionAssert.AreEqual(new[] { previous.RequestId }, extension.Cancelled);
            var latest = extension.Requests.Last();
            string history = Session.ConsoleText;
            int line = Session.ExecutionLine;
            var values = Session.Variables.ToArray();
            Assert.IsFalse(Session.Complete(previous.RunId, previous.RequestId, 111));
            Assert.IsFalse(Session.Complete(previous.RunId, previous.RequestId, 222));
            Session.Advance(.1);
            Assert.IsTrue(Session.IsWaiting);
            Assert.AreEqual(history, Session.ConsoleText);
            Assert.AreEqual(line, Session.ExecutionLine);
            CollectionAssert.AreEquivalent(values, Session.Variables.ToArray());
            Session.Minimize();
            Assert.IsTrue(Session.Complete(latest.RunId, latest.RequestId, 39));
            Assert.IsFalse(Session.Complete(latest.RunId, latest.RequestId, 77));
            Session.Advance(120);
            Assert.IsTrue(Session.IsWaiting);
            Assert.AreEqual(history, Session.ConsoleText);
            Session.Restore();
            FinishRun();
            Assert.AreEqual("39", Session.LastResult.Output);
            Assert.AreEqual(39, Session.LastResult.ExitCode);
            Assert.AreEqual(2, extension.Requests.Count);
        }
    }
}
