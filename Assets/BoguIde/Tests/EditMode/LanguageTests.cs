/*
 * @Author: your name
 * @Description: C 标准库、动态分配、指针权限和资源边界的受限程序
 * @Date: 2026-12-15 12:03:30
 */
using System;
using System.Linq;
using Bogu.Ide.Contracts;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class LanguageTests : BackendFixture
    {
        [TestCase("int *p=malloc(2*sizeof(int)); p[0]=5; p[1]=7; int v=p[0]+p[1]; free(p); return v;", 12)]
        [TestCase("int *p=calloc(2,sizeof(int)); int v=p[0]+p[1]; free(p); return v;", 0)]
        [TestCase("int *p=malloc(sizeof(int)); *p=27; p=realloc(p,2*sizeof(int)); int v=*p; free(p); return v;", 27)]
        [TestCase("int *p=malloc(1024); if(!p) return 19; free(p); return 2;", 19)]
        public void T16_AllocationLimitsAndValidWrites(string statement, int expected)
        {
            var r = Request("#include <stdlib.h>\nint main(void){" + statement + "}");
            r.MaxHeap = 64;
            var result = Execute(r);
            Assert.AreEqual(expected, result.ExitCode);
            Assert.AreEqual(0, result.HeapBytes);
            Assert.IsFalse(result.Diagnostics.Any(d => d.Code == "LEAK"));
        }

        [Test]
        public void T16_LeaksWarnWithoutChangingTheProgramReturn()
        {
            var request = Request("#include <stdlib.h>\nint main(void){int *p=malloc(12);p[0]=42;return p[0];}");
            var result = Execute(request);
            Assert.AreEqual(42, result.ExitCode);
            Assert.IsTrue(result.Diagnostics.Any(d => d.Warning && d.Code == "LEAK"));
        }

        [TestCase("int *p=malloc(sizeof(int));free(p);free(p);return 7;")]
        [TestCase("int *p=malloc(sizeof(int));free(p);return *p;")]
        [TestCase("int *p=malloc(sizeof(int));p[1]=42;free(p);return 7;")]
        [TestCase("int a[2];int b=37;int i=2;return a[i];")]
        [TestCase("int a[2];int i=-1;a[i]=37;return 7;")]
        [TestCase("int *p=NULL;return *p;")]
        [TestCase("int n=0;return 1/n;")]
        public void T16_InvalidAccessStopsPreservesOutputAndAllowsAnotherRun(string statement)
        {
            var invalid = Request("#include <stdio.h>\n#include <stdlib.h>\nint main(void){putchar('X');" + statement + "}");
            invalid.MaxInstructions = 512;
            var result = Execute(invalid, RunState.Failed);
            Assert.AreEqual("X", result.Output);
            Assert.IsTrue(result.Diagnostics.Any(d => !d.Warning && d.Source == ErrorSource.Program),
                string.Join("\n", result.Diagnostics.Select(d => $"{d.Source}: {d.Message}")));
            Assert.AreEqual(13, Execute(Request("int main(void){return 13;}")).ExitCode);
        }

        [TestCase("int main(void){for(;;){}return 0;}")]
        [TestCase("int f(int n){return f(n+1)+1;}int main(void){return f(1);}")]
        public void T16_RecursionAndBusyLoopsHaveFiniteBudgets(string source)
        {
            var request = Request(source);
            request.MaxInstructions = 256;
            request.MaxStack = 8;
            var result = Execute(request, RunState.Failed);
            Assert.IsTrue(result.Diagnostics.Any(d => !d.Warning && d.Source == ErrorSource.Resource));
            Assert.That(result.Instructions, Is.InRange(1L, 256L));
            Assert.AreEqual(9, Execute(Request("int main(void){return 9;}")).ExitCode);
        }

        [TestCase("string.h", "char s[8]=\"cat\"; return strlen(s) + (strcmp(s,\"cat\")==0);", 4)]
        [TestCase("math.h", "return (int)sqrt(81.0)+(int)fabs(-3.0);", 12)]
        [TestCase("stdlib.h", "return atoi(\"-13\") + abs(-27);", 14)]
        [TestCase("stdbool.h", "bool x=true; return x && !false;", 1)]
        [TestCase("limits.h", "return INT_MAX>1000 && CHAR_BIT==8;", 1)]
        [TestCase("stdint.h", "uint8_t v=23; int32_t s=-7; return v+s;", 16)]
        public void StandardLibraryExamplesReturnComputedValues(string header, string body, int value)
        {
            var result = Execute(Request($"#include <{header}>\nint main(void){{{body}}}"));
            Assert.AreEqual(value, result.ExitCode);
        }

        [Test]
        public void StructuresAndTwoDimensionalArraysUseTheirOwnAddresses()
        {
            const string source = "struct Key { int n; }; struct Pair { struct Key key; int v; };\n" +
                "int main(void){ struct Pair obj; struct Pair *p=&obj; int a[2][3];\n" +
                " a[1][2]=7; p->key.n=4; p->v=5; return a[1][2] + obj.key.n * obj.v; }";
            Assert.AreEqual(27, Execute(Request(source)).ExitCode);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExtensionBufferOnlyCopiesBackAuthorizedElements(bool writable)
        {
            var request = Request("#include \"hooks.h\"\nint main(void){int a[2];a[0]=3;a[1]=7;update(a);return a[1];}");
            int[] observed = null;
            request.Functions.Add(new FunctionSpec
            {
                Name = "update", Header = "hooks.h", Signature = "void update(int *values)",
                Lengths = new[] { 2 }, Writable = new[] { writable },
                Invoke = ev =>
                {
                    observed = (int[])ev.Buffers[0].Clone();
                    ev.Buffers[0][1] = 29;
                    return 0;
                }
            });
            var result = Execute(request);
            CollectionAssert.AreEqual(new[] { 3, 7 }, observed);
            Assert.AreEqual(writable ? 29 : 7, result.ExitCode);
        }
    }
}
