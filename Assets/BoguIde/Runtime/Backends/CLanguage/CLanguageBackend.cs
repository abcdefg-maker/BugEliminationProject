/*
 * @Author: your name
 * @Description: 在项目内复用编译产物，隔离每次执行的输入、回调和虚拟内存。
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Bogu.Ide.Contracts;
using global::CLanguage.Interpreter;
using global::CLanguage.Syntax;

namespace Bogu.Ide.CLanguage
{
    public sealed class CLanguageBackend : ICompilerBackend, IProjectCache
    {
        private string cacheKey;
        private ProgramImage cached;
        private readonly HashSet<CLanguageMachine> active = new HashSet<CLanguageMachine>();
        private bool disposed;

        public int CompilationCount { get; private set; }

        public IExecution Start(RunRequest request)
        {
            if (disposed) throw new ObjectDisposedException(nameof(CLanguageBackend));
            if (request == null) throw new ArgumentNullException(nameof(request));
            var result = new RunResult { RunId = request.RunId };
            try
            {
                var key = GetKey(request);
                if (cached == null || key != cacheKey)
                {
                    CompilationCount++;
                    var image = VirtualCompiler.Build(request, result);
                    if (image == null) return new CLanguageMachine(result, request.ProjectVersion);
                    cacheKey = key;
                    cached = image;
                }
                else
                {
                    foreach (var warning in cached.Warnings) result.Diagnostics.Add(Copy(warning));
                }

                var machine = new CLanguageMachine(request, result, cached, Release);
                active.Add(machine);
                return machine;
            }
            catch (BackendFault fault)
            {
                result.Diagnostics.Add(fault.Diagnostic);
            }
            catch (Exception exception)
            {
                result.Diagnostics.Add(new Diagnostic {
                    Code = "COMPILER", Source = ErrorSource.Compiler,
                    Message = "Compiler failed: " + exception.Message
                });
            }
            return new CLanguageMachine(result, request.ProjectVersion);
        }

        // 只缓存源码、编译选项与声明，不捕获绑定到某次运行的委托或输入。
        private static string GetKey(RunRequest request)
        {
            if (request.Sources.Length == 0 || request.Sources.Length > 64 ||
                request.Sources.Distinct().Count() != request.Sources.Length ||
                request.Functions.Count > 128 || request.Files.Count > 512 ||
                string.IsNullOrWhiteSpace(request.Entry))
                throw new BackendFault("MANIFEST", "Invalid source list, entry point or function list.",
                    ErrorSource.Configuration);
            var key = new StringBuilder();
            Action<string> append = s => key.Append(s?.Length ?? -1).Append('|').Append(s);
            append(request.EnvironmentVersion);
            append(request.Entry);
            foreach (var path in request.Sources)
            {
                if (!request.Files.ContainsKey(path) || !path.EndsWith(".c", StringComparison.OrdinalIgnoreCase))
                    throw new BackendFault("SOURCE", "Missing or invalid source: " + path, ErrorSource.Configuration);
                append(path);
            }
            append(null);
            foreach (var path in request.IncludePaths) append(path);
            append(null);
            int total = 0;
            foreach (var file in request.Files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                if (!request.Sources.Contains(file.Key) && !file.Key.EndsWith(".h", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (file.Value == null || file.Value.Length > 262144 || (total += file.Value.Length) > 1048576)
                    throw new BackendFault("SOURCE_LIMIT", "Source size limit exceeded.", ErrorSource.Resource);
                append(file.Key);
                append(file.Value);
            }
            append(null);
            foreach (var spec in request.Functions)
            {
                if (spec == null || spec.Lengths == null || spec.Writable == null ||
                    (spec.Mode == CallMode.Sync && spec.Invoke == null) ||
                    !Enum.IsDefined(typeof(CallMode), spec.Mode))
                    throw new BackendFault("REGISTRATION", "Invalid or incomplete external binding.", ErrorSource.Configuration);
                append(spec.Header);
                append(spec.Name);
                append(spec.Signature);
                append(spec.Mode.ToString());
                append(spec.IsEvent.ToString());
                append(string.Join(",", spec.Lengths));
                append(string.Join(",", spec.Writable));
            }
            return key.ToString();
        }

        internal static Diagnostic Copy(Diagnostic d)
        {
            return new Diagnostic { Code = d.Code, Message = d.Message, Source = d.Source, File = d.File,
                Line = d.Line, Column = d.Column, Warning = d.Warning, Function = d.Function };
        }

        private void Release(CLanguageMachine machine) => active.Remove(machine);

        public void ClearCache()
        {
            cached = null;
            cacheKey = null;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var machine in active.ToArray()) machine.Dispose();
            ClearCache();
        }
    }

    // 缓存只拥有编译后只读的代码和映射。丢弃缓存不使仍在运行的机器失效。
    internal sealed class ProgramImage
    {
        internal Executable Code;
        internal CompiledFunction Entry;
        internal readonly Dictionary<BaseFunction, CallSite> Calls = new Dictionary<BaseFunction, CallSite>();
        internal Diagnostic[] Warnings;
    }

    internal sealed class BackendFault : Exception
    {
        internal readonly Diagnostic Diagnostic;

        internal BackendFault(string code, string message, ErrorSource source = ErrorSource.Program,
            Location location = default) : base(message)
        {
            Diagnostic = new Diagnostic { Code = code, Message = message, Source = source };
            Locate(Diagnostic, location);
        }

        internal static void Locate(Diagnostic diagnostic, Location loc)
        {
            if (loc.Document == null || loc.Line < 1) return;
            diagnostic.File = loc.Document.Path;
            diagnostic.Line = loc.Line;
            // CLanguage 0.23.230 的首行从第 2 列开始，换行后从第 1 列开始。
            diagnostic.Column = Math.Max(1, loc.Column - (loc.Line == 1 ? 1 : 0));
        }
    }
}
