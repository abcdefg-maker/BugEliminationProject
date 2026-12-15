/*
 * @Author: your name
 * @Description: 扩展复合数据、真实字节流和跨对象访问边界回归
 * @Date: 2026-12-15 12:11:40
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class BoundaryTests : BackendFixture
    {
        [Test]
        public void Utf8GetcharAndPutcharPreserveTheOriginalByteStream()
        {
            const string input = "A中文β + 7\n";
            var request = Request("#include <stdio.h>\nint main(void){int c; int bytes=0; " +
                "while((c=getchar())!=EOF){ putchar(c); ++bytes; } return bytes;}", input);
            var result = Execute(request);
            Assert.AreEqual(input, result.Output);
            Assert.AreEqual(System.Text.Encoding.UTF8.GetByteCount(input), result.ExitCode);
        }

        [TestCase("int *p=NULL; return p[1];")]
        [TestCase("int m[2][3];int k=3;m[1][0]=31;return m[0][k];")]
        [TestCase("int a[2];memset(a,0,sizeof(a)+1);return 0;")]
        [TestCase("int a[2];int b[3];memcpy(a,b,sizeof(b));return 0;")]
        [TestCase("int *p=malloc(4);*p=11;free(p);int *q=malloc(4);*q=12;return *p;")]
        public void T16_OtherObjectsCannotMakeAnInvalidReferenceValid(string body)
        {
            var request = Request("#include <stdlib.h>\n#include <string.h>\n#include <stdio.h>\n" +
                "int main(void){putchar('b');" + body + "}");
            request.MaxInstructions = 512;
            var result = Execute(request, RunState.Failed);
            Assert.AreEqual("b", result.Output);
            Assert.IsTrue(result.Diagnostics.Any(d => !d.Warning && d.Source == ErrorSource.Program));
        }

        [Test]
        public void T15_MissingDefinitionCannotBecomeAnImplicitZeroReturn()
        {
            var result = Execute(Request("int external_value(int n);\nint main(void){return external_value(8);}"),
                RunState.Failed);
            Assert.AreEqual(0, result.Instructions);
        }

        [Test]
        public void T06_ScopeShadowingAndNotificationDispatchUseTheCorrectCaller()
        {
            var request = Request("#include \"watch.h\"\nint main(void){int n=3;\n" +
                " {int n=22; observe(n);}\n observe(n);\n return n;}");
            var values = new List<string>();
            request.Functions.Add(new FunctionSpec
            {
                Header = "watch.h", Name = "observe", Signature = "void observe(int v)", Mode = CallMode.Notify,
                Invoke = e => { values.Add(e.Variables["n"] + "/" + e.Arguments[0]); return 0; }
            });
            Assert.AreEqual(3, Execute(request).ExitCode);
            CollectionAssert.AreEqual(new[] { "22/22", "3/3" }, values);
        }

        [Test]
        public void TwoDimensionalBufferWritesOnlyTheBoundedMatrix()
        {
            var request = Request("#include \"matrix.h\"\nint main(void){int a[2][2];" +
                "a[0][0]=11; a[0][1]=12; a[1][0]=13; a[1][1]=14; update(a);return a[1][0];}");
            int[] received = null;
            request.Functions.Add(new FunctionSpec
            {
                Header = "matrix.h", Name = "update", Signature = "int update(int a[][2])",
                Lengths = new[] { 4 }, Writable = new[] { true },
                Invoke = e => { received = e.Buffers[0].ToArray(); e.Buffers[0][2] = 88; return 0; }
            });
            Assert.AreEqual(88, Execute(request).ExitCode);
            CollectionAssert.AreEqual(new[] { 11, 12, 13, 14 }, received);
        }

        [Test]
        public void RegisteredStructPointerWritesBackOnlyItsDeclaredFields()
        {
            var request = Request("#include \"pairs.h\"\nint main(void){Pair p;p.a=6;p.b=11;adjust(&p);return p.a+p.b;}");
            request.Files["pairs.h"] = "typedef struct Pair {int a;int b;} Pair;\n";
            request.Functions.Add(new FunctionSpec
            {
                Header = "pairs.h", Name = "adjust", Signature = "int adjust(Pair *p)",
                Lengths = new[] { 2 }, Writable = new[] { true },
                Invoke = e => { e.Buffers[0][1] += 23; return 0; }
            });
            Assert.AreEqual(40, Execute(request).ExitCode);
        }

        [Test]
        public void T11_AsyncBufferWritesRequireMatchingRequestAndExactLength()
        {
            var request = Request("#include \"write.h\"\nint main(void){int a[2];a[0]=9;a[1]=5;fill(a);return a[0];}");
            request.Functions.Add(new FunctionSpec
            {
                Header = "write.h", Name = "fill", Signature = "int fill(int *a)", Mode = CallMode.Async,
                Lengths = new[] { 2 }, Writable = new[] { true }, Invoke = _ => 0
            });
            using (var run = Backend.Start(request))
            {
                AdvanceTo(run, RunState.Waiting);
                var call = run.Pending;
                call.Buffers[0] = new[] { 77, 88, 99 };
                Assert.IsFalse(run.Complete(call.RequestId + 1, 0));
                Assert.IsTrue(run.Complete(call.RequestId, 0));
                AdvanceTo(run, RunState.Failed);
                Assert.IsTrue(run.Result.Diagnostics.Any(d => !d.Warning && d.Source == ErrorSource.External));
            }
        }
    }
}
