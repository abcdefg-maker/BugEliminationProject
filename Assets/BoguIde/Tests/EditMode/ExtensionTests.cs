/*
 * @Author: your name
 * @Description: 事件前停、延迟回执、异步取消和扩展隔离
 * @Date: 2026-12-15 11:59:20
 */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Bogu.Ide.Contracts;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class ExtensionTests : BackendFixture
    {
        // 这里仅提供项目的宿主扩展。全部计算、挂起与恢复交给 C 后端。
        private RunRequest WithHook(Func<ExecutionEvent, int> action, CallMode mode = CallMode.Sync,
            string statement = "return report(7);")
        {
            var request = Request("#include \"hooks.h\"\nint main(void){\n " + statement + "\n}\n");
            request.Functions.Add(new FunctionSpec
            {
                Header = "hooks.h", Name = "report", Signature = "int report(int index)", Invoke = action, Mode = mode
            });
            return request;
        }

        [Test]
        public void T06_BreakpointPrecedesDispatchAndAStepAdvancesOnlyOneIteration()
        {
            var seen = new List<int>();
            var request = WithHook(e => { seen.Add(e.Arguments[0]); return 2; },
                statement: "int sum=0;\n for(int i=0; i<3; ++i){\n  sum += report(i);\n }\n return sum;");
            request.Breakpoints.Add(Main + ":5");
            using (var run = Backend.Start(request))
            {
                AdvanceTo(run, RunState.Breakpoint);
                Assert.IsEmpty(seen);
                var first = run.Pending;
                Assert.AreEqual(5, first.Line);
                Assert.AreEqual(Main, first.File);
                Assert.AreEqual(request.RunId, first.RunId);
                Assert.AreEqual(0, first.Arguments[0]);
                Assert.AreEqual("0", first.Variables["i"]);
                long before = run.Result.Instructions;
                run.Advance(1000, 99);
                Assert.AreEqual(before, run.Result.Instructions);
                Assert.IsEmpty(seen);
                run.Resume(true);
                AdvanceTo(run, RunState.Breakpoint);
                CollectionAssert.AreEqual(new[] { 0 }, seen);
                Assert.AreEqual(1, run.Pending.Arguments[0]);
                Assert.AreEqual("1", run.Pending.Variables["i"]);
                Assert.AreEqual("0", first.Variables["i"]);
                run.Resume(false);
                AdvanceTo(run, RunState.Breakpoint);
                CollectionAssert.AreEqual(new[] { 0, 1 }, seen);
                run.Resume(false);
                AdvanceTo(run, RunState.Completed);
                Assert.AreEqual(6, run.Result.ExitCode);
                CollectionAssert.AreEqual(new[] { 0, 1, 2 }, seen);
            }
        }

        [Test]
        public void T06_StepHonorsShortCircuitAndDistinctCallSites()
        {
            var seen = new List<int>();
            var request = WithHook(e => { seen.Add(e.Arguments[0]); return 1; },
                statement: "int i=1;\n if (i==0 && report(42)) return 1;\n report(i++);\n report(i);\n return i;");
            request.Step = true;
            using (var run = Backend.Start(request))
            {
                AdvanceTo(run, RunState.Breakpoint);
                Assert.AreEqual(5, run.Pending.Line);
                Assert.IsEmpty(seen);
                run.Resume(true);
                AdvanceTo(run, RunState.Breakpoint);
                Assert.AreEqual(6, run.Pending.Line);
                CollectionAssert.AreEqual(new[] { 1 }, seen);
                run.Resume(false);
                AdvanceTo(run, RunState.Completed);
                CollectionAssert.AreEqual(new[] { 1, 2 }, seen);
                Assert.AreEqual(2, run.Result.ExitCode);
            }
        }

        [Test]
        public void T08_T15_IdenticalSignatureNeverPinsOldBindingsOrOutput()
        {
            var captures = new List<int>();
            var a = WithHook(e => { captures.Add(1); return 21; });
            var b = WithHook(e => { captures.Add(2); return 77; });
            using (var first = Backend.Start(a))
            using (var second = Backend.Start(b))
            {
                AdvanceTo(second, RunState.Completed);
                AdvanceTo(first, RunState.Completed);
                Assert.AreEqual(21, first.Result.ExitCode);
                Assert.AreEqual(77, second.Result.ExitCode);
                Assert.AreEqual(1, Backend.CompilationCount);
            }
            CollectionAssert.AreEqual(new[] { 2, 1 }, captures);
            var changed = WithHook(_ => 13);
            changed.Functions[0].Signature = "int report(long index)";
            Assert.AreEqual(13, Execute(changed).ExitCode);
            Assert.AreEqual(2, Backend.CompilationCount);
        }

        [Test]
        public void T10_HandledFailureAndExternalFaultAreDifferentOutcomes()
        {
            const string statement = "return report(8)==-1 ? 72 : 27;";
            Assert.AreEqual(72, Execute(WithHook(_ => -1, statement: statement)).ExitCode);
            var failure = WithHook(_ => throw new InvalidOperationException("Injected failure"), statement: statement);
            RequireHookFault(Execute(failure, RunState.Failed));
        }

        private static void RequireHookFault(RunResult result)
        {
            Assert.IsTrue(result.Diagnostics.Any(d =>
                d.Source == ErrorSource.External && (d.Function == "report" || d.Message.Contains("report"))),
                string.Join("\n", result.Diagnostics.Select(d => $"{d.Source} {d.Function} {d.Message}")));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T10_TimeoutAndUnloadDoNotReturnFakeZero(bool unload)
        {
            bool online = true;
            var request = WithHook(_ => 0, CallMode.Async, "report(7); return 22;");
            request.Functions[0].IsAvailable = () => online;
            request.MaxWaitSeconds = 1;
            using (var run = Backend.Start(request))
            {
                AdvanceTo(run, RunState.Waiting);
                long before = run.Result.Instructions;
                run.Advance(1024, .25);
                Assert.AreEqual(RunState.Waiting, run.State);
                Assert.AreEqual(before, run.Result.Instructions);
                online = !unload;
                run.Advance(1024, unload ? .01 : 1.0);
                Assert.AreEqual(RunState.Failed, run.State, Report(run));
                Assert.AreNotEqual(22, run.Result.ExitCode);
                RequireHookFault(run.Result);
            }
        }

        [Test]
        public void T11_TwoOutstandingMachinesRejectForeignAndDuplicateSignals()
        {
            var first = WithHook(_ => 0, CallMode.Async, "return 3+report(7);");
            var second = WithHook(_ => 0, CallMode.Async, "return 3+report(7);");
            var cancelled = new List<long>();
            first.Functions[0].Cancel = cancelled.Add;
            using (var old = Backend.Start(first))
            using (var fresh = Backend.Start(second))
            {
                AdvanceTo(old, RunState.Waiting);
                var oldId = old.Pending.RequestId;
                old.Stop();
                old.Stop();
                CollectionAssert.AreEqual(new[] { oldId }, cancelled);
                AdvanceTo(fresh, RunState.Waiting);
                var current = fresh.Pending;
                Assert.IsFalse(old.Complete(oldId, 99));
                Assert.IsFalse(old.Complete(oldId, 98));
                Assert.IsFalse(fresh.Complete(current.RequestId + 1, 97));
                Assert.AreEqual(RunState.Waiting, fresh.State);
                Assert.AreEqual(current.RequestId, fresh.Pending.RequestId);
                Assert.IsTrue(fresh.Complete(current.RequestId, 10));
                Assert.IsFalse(fresh.Complete(current.RequestId, 40));
                AdvanceTo(fresh, RunState.Completed);
                Assert.AreEqual(13, fresh.Result.ExitCode);
                Assert.AreEqual(RunState.Stopped, old.State);
            }
        }

        [Test]
        public void T11_WaitingCallCannotExecuteTwiceOnResumption()
        {
            var invocations = new List<int>();
            var request = WithHook(e => { invocations.Add(e.Arguments[0]); return 0; }, CallMode.Async,
                "int n=report(3); return report(n)+1;");
            using (var run = Backend.Start(request))
            {
                AdvanceTo(run, RunState.Waiting);
                long previous = run.Pending.RequestId;
                Assert.IsTrue(run.Complete(previous, 12));
                AdvanceTo(run, RunState.Waiting);
                Assert.AreNotEqual(previous, run.Pending.RequestId);
                Assert.IsFalse(run.Complete(previous, 99));
                Assert.IsTrue(run.Complete(run.Pending.RequestId, 19));
                AdvanceTo(run, RunState.Completed);
                CollectionAssert.AreEqual(new[] { 3, 12 }, invocations);
                Assert.AreEqual(20, run.Result.ExitCode);
            }
        }

        [TestCase("duplicate")]
        [TestCase("library")]
        [TestCase("declaration")]
        public void T15_InvalidRegistrationsPreventExecution(string conflict)
        {
            int called = 0;
            var request = WithHook(_ => ++called);
            switch (conflict)
            {
                case "duplicate":
                    request.Functions.Add(request.Functions[0]);
                    break;
                case "library":
                    request.Functions.Add(new FunctionSpec
                    {
                        Header = "hooks.h", Name = "getchar", Signature = "int getchar(void)", Invoke = _ => 5
                    });
                    break;
                case "declaration":
                    request.Files[Main] = "void report(char *value);\n" + request.Files[Main];
                    break;
            }
            Execute(request, RunState.Failed);
            Assert.AreEqual(0, called);
        }

        [Test, Category("Stress")]
        public void T11_CancelFiveHundredRequestsAndRejectLateCompletions()
        {
            int issued = 0, cancelled = 0;
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < 500; i++)
            {
                var request = WithHook(_ => ++issued, CallMode.Async);
                request.Functions[0].Cancel = _ => cancelled++;
                using (var run = Backend.Start(request))
                {
                    AdvanceTo(run, RunState.Waiting);
                    long pending = run.Pending.RequestId;
                    run.Stop();
                    Assert.IsFalse(run.Complete(pending, i));
                    Assert.IsFalse(run.Complete(pending, -i));
                    run.Advance(32);
                    Assert.AreEqual(RunState.Stopped, run.State);
                }
                Assert.Less(timer.Elapsed.TotalSeconds, 30);
            }
            Assert.AreEqual(500, issued);
            Assert.AreEqual(500, cancelled);
            Assert.AreEqual(1, Backend.CompilationCount);
            TestContext.WriteLine($"Issued and cancelled 500 requests in {timer.ElapsedMilliseconds} ms.");
        }
    }
}
