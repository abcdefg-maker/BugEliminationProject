/*
 * @Author: your name
 * @Description: 虚拟头文件、诊断身份和宿主确认等待环的协议回归
 * @Date: 2026-12-15 12:17:20
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;
using Bogu.Ide.Core;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class ProtocolTests : SessionFixture
    {
        // 宿主只提供声明和回调，头文件展开、编译与执行都由正式代码完成。
        private sealed class ProbeExtension : IProjectExtension
        {
            public bool ShowHeader = true, Wait;
            public int Calls, Cancels;
            public ExecutionEvent Current;
            public IEnumerable<FunctionSpec> Bind(RunContext context)
            {
                yield return new FunctionSpec
                {
                    Header = "external.h", Name = "deliver", Signature = "int deliver(int n)",
                    Description = "回传数值", EnglishDescription = "Return a value",
                    Mode = Wait ? CallMode.Async : CallMode.Sync, ShowHeader = ShowHeader,
                    Invoke = e => { ++Calls; Current = e; return e.Arguments[0] + 3; },
                    Cancel = _ => ++Cancels
                };
            }
        }

        private static ProjectSpec Probe(ProbeExtension extension, bool manual = false)
        {
            var project = new ProjectSpec
            {
                Id = "protocol", Version = "qa-v4", Sources = new[] { Main }, DefaultFile = Main,
                Events = new[] { "deliver" }, Watches = new[] { "value" }
            };
            project.Documents.Add(new FileSpec(Main,
                new Piece("#include \"external.h\"\nint main(void){\nint value=17;\nreturn deliver(value);\n}")));
            if (manual) project.Documents.Add(new FileSpec("external.h", new Piece("#define FACTOR 3\n")));
            project.Extensions.Add(extension);
            return project;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T15_VisibleHeaderIncludesUserTypesAndBilingualNotes(bool manual)
        {
            var extension = new ProbeExtension();
            OpenSession(Probe(extension, manual));
            const string file = "external.h";
            Assert.AreEqual(0, extension.Calls);
            Assert.AreEqual(1, Session.Files.Count(f => f == file));
            Assert.IsTrue(Session.ReadOnly(file));
            Session.Editing = true;
            Assert.IsFalse(Session.Edit(file, 0, 0, "int x;"));
            if (manual) StringAssert.Contains("#define FACTOR 3", Session.Text(file));
            StringAssert.Contains("回传数值", Session.Text(file));
            StringAssert.Contains("int deliver(int n);", Session.Text(file));
            Assert.AreEqual(file, Session.Definition("deliver")?.Path);
            Session.English = true;
            StringAssert.Contains("Return a value", Session.Text(file));
            StringAssert.DoesNotContain("回传数值", Session.Text(file));
            Assert.IsFalse(Session.HasChanges);
            Session.Run();
            FinishRun();
            Assert.AreEqual(20, Session.LastResult.ExitCode);
            Assert.AreEqual(1, extension.Calls);
        }

        [Test]
        public void T15_HiddenHeaderRemainsUsableWithoutAGraphicsStage()
        {
            var extension = new ProbeExtension { ShowHeader = false };
            OpenSession(Probe(extension));
            CollectionAssert.DoesNotContain(Session.Files, "external.h");
            Assert.IsFalse(Session.HasGraphics);
            Session.Run();
            FinishRun();
            Assert.AreEqual(20, Session.LastResult.ExitCode);
        }

        [Test]
        public void T07_CompileDiagnosticsRemainTiedToTheirOriginalRun()
        {
            var project = Template();
            project.Version = "qa-v4";
            OpenSession(project);
            Session.Editing = true;
            Set("count", "const int count = ;");
            Session.Run();
            Until(() => !Session.IsRunning);
            var first = Session.Diagnostics.First(d => !d.Warning);
            long captured = Session.RunId;
            Assert.AreEqual(captured, first.RunId);
            Assert.AreEqual(project.Version, first.ProjectVersion);
            Session.Run();
            Until(() => !Session.IsRunning);
            var second = Session.Diagnostics.First(d => !d.Warning);
            Assert.AreEqual(captured, first.RunId);
            Assert.AreEqual(Session.RunId, second.RunId);
            Assert.AreNotEqual(first.RunId, second.RunId);
            Assert.AreEqual(project.Version, second.ProjectVersion);
            int previous = Session.ConsoleText.IndexOf(first.Message, StringComparison.Ordinal);
            int current = Session.ConsoleText.LastIndexOf(second.Message, StringComparison.Ordinal);
            Assert.GreaterOrEqual(previous, 0);
            Assert.Greater(current, previous);
            Assert.IsNull(Session.ConsoleDiagnosticAt(previous));
            Assert.AreSame(second, Session.ConsoleDiagnosticAt(current));
            Assert.IsNull(Session.ConsoleDiagnosticAt(Session.ConsoleText.Length));
            Assert.IsTrue(Session.Undo(Main));
            Assert.IsNull(Session.ConsoleDiagnosticAt(current));
            Set("setup", "printf(\"src/main.c:4  C1001  Syntax error\");");
            Session.Run();
            FinishRun();
            int printed = Session.ConsoleText.LastIndexOf("src/main.c:4", StringComparison.Ordinal);
            Assert.Greater(printed, current);
            Assert.IsNull(Session.ConsoleDiagnosticAt(printed));
        }

        [Test]
        public void T10_TimeoutIsDistinctFromAHostConfirmedDeadlock()
        {
            var extension = new ProbeExtension { Wait = true };
            var project = Probe(extension);
            project.ShowDeadlockAlert = false;
            OpenSession(project);
            Session.Run();
            Until(() => Session.IsWaiting);
            var old = extension.Current;
            Session.Advance(project.MaxWaitSeconds + 1);
            Assert.IsFalse(Session.IsRunning);
            var timeout = Session.Diagnostics.First(d => !d.Warning);
            Assert.AreEqual(ErrorSource.External, timeout.Source);
            Assert.AreEqual("TIMEOUT", timeout.Code);
            Assert.AreEqual(Session.RunId, timeout.RunId);
            Assert.AreEqual(project.Version, timeout.ProjectVersion);

            Session.Run();
            Until(() => Session.IsWaiting);
            var latest = extension.Current;
            Assert.IsFalse(Session.ShowDeadlockAlert);
            Assert.AreEqual("17", Session.Variables["value"]);
            Assert.IsNotEmpty(Session.VariableTypes["value"]);
            const string cycle = "A -> B -> A";
            Assert.IsFalse(Session.ReportDeadlock(old.RunId, old.RequestId, cycle));
            Assert.IsFalse(Session.ReportDeadlock(latest.RunId, latest.RequestId, ""));
            Assert.IsFalse(Session.ReportDeadlock(latest.RunId, old.RequestId, cycle));
            Assert.IsTrue(Session.IsWaiting);
            Session.Minimize();
            Assert.IsTrue(Session.ReportDeadlock(latest.RunId, latest.RequestId, cycle));
            Assert.IsFalse(Session.Complete(latest.RunId, latest.RequestId, 5));
            Session.Advance(100);
            Assert.IsTrue(Session.IsWaiting);
            Session.Restore();
            Session.Advance();
            Assert.IsFalse(Session.IsRunning);
            Assert.AreEqual(2, extension.Cancels);
            Assert.AreEqual("17", Session.Variables["value"]);
            var result = Session.Diagnostics.Single(d => !d.Warning);
            Assert.AreEqual("DEADLOCK", result.Code);
            Assert.AreEqual(ErrorSource.External, result.Source);
            Assert.AreEqual(latest.RunId, result.RunId);
            Assert.AreEqual(project.Version, result.ProjectVersion);
            StringAssert.Contains(cycle, result.Message);
            Assert.IsFalse(Session.ReportDeadlock(latest.RunId, latest.RequestId, cycle));
            Assert.IsFalse(Session.Complete(latest.RunId, latest.RequestId, 99));
        }

        [Test]
        public void T11_ACompletedRequestCannotTurnIntoADeadlock()
        {
            var extension = new ProbeExtension { Wait = true };
            OpenSession(Probe(extension));
            Session.Run();
            Until(() => Session.IsWaiting);
            var current = extension.Current;
            Session.Pause();
            Assert.IsTrue(Session.Complete(current.RunId, current.RequestId, 12));
            Assert.IsFalse(Session.ReportDeadlock(current.RunId, current.RequestId, "A -> A"));
            Session.Continue();
            FinishRun();
            Assert.AreEqual(12, Session.LastResult.ExitCode);
            Assert.AreEqual(0, extension.Cancels);
        }
    }
}
