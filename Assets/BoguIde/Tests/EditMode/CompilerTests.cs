/*
 * @Author: your name
 * @Description: 真实虚拟工程的编译、输入、输出与运行隔离验收
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Bogu.Ide.CLanguage;
using Bogu.Ide.Contracts;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    // 每个用例独享后端。只在同一个用例内部保留缓存。
    public abstract class BackendFixture
    {
        protected const string Main = "src/task.c";
        protected ICompilerBackend Backend;
        private long nextId;

        [SetUp]
        public void CreateBackend()
        {
            Backend = new CLanguageBackend();
            nextId = 1;
        }

        [TearDown]
        public void DisposeBackend() => Backend.Dispose();

        // 仅通过对外契约提交虚拟源码。
        protected RunRequest Request(string source, string input = "")
        {
            var request = new RunRequest { RunId = nextId++, Input = input, Sources = new[] { Main } };
            request.Files[Main] = source;
            return request;
        }

        protected static string Report(IExecution run)
        {
            return string.Join("\n", run.Result.Diagnostics.Select(d =>
                $"{d.Source}/{d.Code} {d.File}({d.Line},{d.Column}) {d.Function} {d.Message}"));
        }

        // 先让出控制权再轮询，防止实现故障导致测试长时间占用主线程。
        protected static void AdvanceTo(IExecution run, RunState expected)
        {
            for (int i = 0; i < 2048 && run.State == RunState.Running; i++)
                run.Advance(256, 0.016);
            Assert.AreEqual(expected, run.State, Report(run));
        }

        protected RunResult Execute(RunRequest request, RunState expected = RunState.Completed)
        {
            using (var run = Backend.Start(request))
            {
                AdvanceTo(run, expected);
                Assert.AreEqual(request.RunId, run.Result.RunId);
                if (expected == RunState.Failed)
                    Assert.IsTrue(run.Result.Diagnostics.Any(d => !d.Warning && d.Message.Length > 0 && d.Code.Length > 0), Report(run));
                return run.Result;
            }
        }
    }

    public sealed class CompilerTests : BackendFixture
    {
        // T01、T08。入口读取三个任意整数。计算值同时依赖头文件、第二编译单元和全局初值。
        private RunRequest Project(string input, int bias = 2)
        {
            var request = Request(
                "#include <stdio.h>\n#include \"calc.h\"\nint seed = 41;\n" +
                "int main(void) {\n int a, b, c;\n if (scanf(\"%d%d%d\", &a, &b, &c) != 3) return 3;\n" +
                " printf(\"%d/%d\\n\", calc(a,b,c), ++seed);\n return 0;\n}", input);
            request.Sources = new[] { Main, "src/calc.c" };
            request.IncludePaths = new[] { "include" };
            request.Files["include/calc.h"] = $"#define BIAS {bias}\nint calc(int a, int b, int c);\n";
            request.Files["src/calc.c"] = "#include \"calc.h\"\nint calc(int a,int b,int c){return a*b-c+BIAS;}";
            request.Files["README.md"] = "# Notes\nint main(void){ return 999; }";
            request.Files["tests/excluded.c"] = "int main(void){ intentionally broken syntax }";
            return request;
        }

        [Test]
        public void T01_T08_ManifestAndCacheRespectInputsHeadersAndEnvironment()
        {
            Assert.AreEqual("4/42\n", Execute(Project("2 3 4")).Output);
            int builds = Backend.CompilationCount;
            Assert.AreEqual(1, builds);
            var changedInput = Project("-7 4 5\n");
            changedInput.Breakpoints.Add(Main + ":5");
            Assert.AreEqual("-31/42\n", Execute(changedInput).Output);
            Assert.AreEqual(builds, Backend.CompilationCount);
            Assert.AreEqual(3, Execute(Project("42")).ExitCode);
            Assert.AreEqual("11/42\n", Execute(Project("2 3 4", 9)).Output);
            Assert.AreEqual(builds + 1, Backend.CompilationCount);
            var changedEnvironment = Project("3 3 5", 9);
            changedEnvironment.EnvironmentVersion = "next";
            Assert.AreEqual("13/42\n", Execute(changedEnvironment).Output);
            Assert.AreEqual(builds + 2, Backend.CompilationCount);
        }

        [Test]
        public void T07_ErrorInSecondUnitCannotFallBackToPreviousBinary()
        {
            Assert.AreEqual("4/42\n", Execute(Project("2 3 4")).Output);
            var broken = Project("3 3 3");
            broken.Files["src/calc.c"] = "#include \"calc.h\"\nint calc(int a,int b,int c){\n return a + ;\n}";
            var messages = new List<string>();
            broken.OnOutput = (_, text) => messages.Add(text);
            var error = Execute(broken, RunState.Failed);
            Assert.IsEmpty(error.Output);
            Assert.IsEmpty(messages);
            var d = error.Diagnostics.First(e => !e.Warning);
            Assert.AreEqual("src/calc.c", d.File);
            Assert.That(d.Line, Is.InRange(2, 4));
            Assert.AreEqual("8/42\n", Execute(Project("3 3 3")).Output);
        }

        [TestCase("missing.h")]
        [TestCase("../../outside.h")]
        [TestCase("/forbidden.h")]
        public void VirtualIncludesNeverFallBackToTheHost(string header)
        {
            var request = Request($"#include \"{header}\"\nint main(void){{return 0;}}");
            var result = Execute(request, RunState.Failed);
            Assert.AreEqual(0, result.Instructions);
        }

        [Test]
        public void T09_StandardStreamsPreserveOrderAndEof()
        {
            var request = Request("#include <stdio.h>\nint main(void){\n" +
                " int a=getchar(); int b=getchar(); int c=getchar();\n" +
                " putchar(a); fprintf(stderr,\"warn\"); printf(\"%d\",b==EOF && c==EOF); return 11; }", "Z");
            var observed = new List<string>();
            request.OnOutput = (isError, chunk) =>
            {
                foreach (char value in chunk)
                    observed.Add((isError ? "err/" : "out/") + value);
            };
            var result = Execute(request);
            Assert.AreEqual(11, result.ExitCode);
            Assert.AreEqual("Z1", result.Output);
            Assert.AreEqual("warn", result.ErrorOutput);
            CollectionAssert.AreEqual(new[] { "out/Z", "err/w", "err/a", "err/r", "err/n", "out/1" }, observed);
        }

        [Test]
        public void T09_ClearDisplayDoesNotRefillTheExecutionOutputBudget()
        {
            var request = Request("#include <stdio.h>\nint main(void){for(int i=0;i<128;i++){putchar('x');}return 0;}");
            request.MaxOutput = 32;
            var screen = new List<string>();
            request.OnOutput = (_, text) => screen.Add(text);
            using (var run = Backend.Start(request))
            {
                for (int i = 0; i < 512 && screen.Count == 0 && run.State == RunState.Running; i++)
                    run.Advance(1);
                Assert.IsNotEmpty(screen);
                Assert.AreEqual(RunState.Running, run.State);
                screen.Clear();
                AdvanceTo(run, RunState.Failed);
                Assert.AreEqual(32, run.Result.Output.Length);
                Assert.IsTrue(run.Result.Diagnostics.Any(d => d.Source == ErrorSource.Resource), Report(run));
                Assert.Less(string.Concat(screen).Length, 32);
            }
            Assert.AreEqual(5, Execute(Request("int main(void){return 5;}")).ExitCode);
        }

        [Test]
        public void T16_UnboundedLoopYieldsAndRespondsToStop()
        {
            using (var run = Backend.Start(Request("int main(void){int i=0;while(1){i=(i+1)%100;}return i;}")))
            {
                run.Advance(17);
                Assert.AreEqual(RunState.Running, run.State, Report(run));
                Assert.That(run.Result.Instructions, Is.InRange(1L, 17L));
                run.Stop();
                long stop = run.Result.Instructions;
                run.Advance(500);
                Assert.AreEqual(RunState.Stopped, run.State);
                Assert.AreEqual(stop, run.Result.Instructions);
            }
        }

        [Test, Category("Stress")]
        public void RecompileAndExecuteFiveHundredDistinctPrograms()
        {
            var timer = Stopwatch.StartNew();
            double slowest = 0;
            for (int i = 0; i < 500; i++)
            {
                var start = timer.Elapsed.TotalMilliseconds;
                int value = i % 23 - 11;
                var request = Request("#include <stdio.h>\nint main(void){int n; scanf(\"%d\",&n); " +
                    $"printf(\"%d\", n*3+{i}); return 0;}}", value.ToString());
                Assert.AreEqual((value * 3 + i).ToString(), Execute(request).Output, "Iteration " + i);
                slowest = Math.Max(slowest, timer.Elapsed.TotalMilliseconds - start);
                Assert.Less(timer.Elapsed.TotalSeconds, 55, "Compilation stress exceeded its time budget.");
            }
            Assert.AreEqual(500, Backend.CompilationCount);
            TestContext.WriteLine($"Compiled and ran 500 programs in {timer.ElapsedMilliseconds} ms, slowest {slowest:F2} ms.");
        }
    }
}
