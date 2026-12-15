/*
 * @Author: your name
 * @Description: 逐条推进真实虚拟机，在外部调用前暂停、处理异步回填和统一释放。
 * @Date: 2026-12-15 12:01:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Bogu.Ide.Contracts;
using global::CLanguage;
using global::CLanguage.Interpreter;
using global::CLanguage.Types;

namespace Bogu.Ide.CLanguage
{
    internal sealed class CLanguageMachine : IExecution
    {
        private static long nextId;
        private readonly long instructionLimit;
        private readonly string projectVersion;
        private readonly int frameLimit;
        private readonly double waitLimit;
        private readonly HashSet<string> breakpoints;
        private readonly Action<CLanguageMachine> release;
        private readonly Dictionary<string, FunctionSpec> functions;
        private Action<ExecutionEvent> publish;
        private ProgramImage image;
        private CInterpreter vm;
        private VirtualMemory memory;
        private StandardLibrary library;
        private CallSite site;
        private FunctionSpec binding;
        private ExecutionFrame caller;
        private string functionName;
        private long sequence;
        private long waitingId;
        private double elapsed;
        private bool step;
        private bool initializing;
        private bool advancing, finishing;

        public RunState State { get; private set; }
        public RunResult Result { get; }
        public ExecutionEvent Pending { get; private set; }

        // 只给本次执行持有的诊断写入身份。缓存警告始终保留无身份的副本。
        private void IdentifyDiagnostics()
        {
            foreach (var diagnostic in Result.Diagnostics)
            {
                diagnostic.RunId = Result.RunId;
                diagnostic.ProjectVersion = projectVersion;
            }
        }

        internal CLanguageMachine(RunResult failed, string version)
        {
            Result = failed;
            projectVersion = version ?? "";
            IdentifyDiagnostics();
            State = RunState.Failed;
        }

        internal CLanguageMachine(RunRequest request, RunResult result, ProgramImage program,
            Action<CLanguageMachine> onRelease)
        {
            Result = result;
            projectVersion = request.ProjectVersion ?? "";
            IdentifyDiagnostics();
            release = onRelease;
            image = program;
            instructionLimit = Math.Min(2000000, Math.Max(1, request.MaxInstructions));
            frameLimit = Math.Min(256, Math.Max(1, request.MaxStack));
            waitLimit = double.IsNaN(request.MaxWaitSeconds) ? 30 : Math.Max(0, Math.Min(300, request.MaxWaitSeconds));
            step = request.Step;
            breakpoints = request.Breakpoints;
            // 回调可报告失效，但不得在等待期间通过修改原配置扩大写回范围。
            functions = request.Functions.ToDictionary(f => f.Name, f => new FunctionSpec {
                Name = f.Name, Mode = f.Mode, IsEvent = f.IsEvent, Invoke = f.Invoke,
                Cancel = f.Cancel, IsAvailable = f.IsAvailable,
                Lengths = (int[])f.Lengths.Clone(), Writable = (bool[])f.Writable.Clone()
            });
            publish = request.OnEvent;
            int heap = Math.Min(65536, Math.Max(0, request.MaxHeap));
            vm = new CInterpreter(program.Code, VirtualMemory.StackSize + heap, frameLimit + 2) { CpuSpeed = 1 };
            memory = new VirtualMemory(vm, result);
            library = new StandardLibrary(vm, memory, request, result);
            vm.Reset("__cinit");
            initializing = vm.ActiveFrame != null;
            if (!initializing) vm.Call(image.Entry);
            memory.Enter(vm.ActiveFrame);
            State = RunState.Running;
        }

        public void Advance(int budget, double deltaSeconds = 0)
        {
            if (advancing || (State != RunState.Running && State != RunState.Waiting)) return;
            advancing = true;
            try
            {
                if (State == RunState.Waiting)
                {
                    CheckRegistration();
                    if (deltaSeconds > 0) elapsed += deltaSeconds;
                    if (elapsed >= waitLimit) throw External("TIMEOUT", "External call timed out.");
                    return;
                }
                for (int i = 0; i < budget && State == RunState.Running; i++)
                {
                    if (Result.Instructions >= instructionLimit)
                        throw new BackendFault("INSTRUCTIONS", "Instruction limit exceeded.", ErrorSource.Resource);
                    var current = vm.ActiveFrame;
                    functionName = current.Function.Name;
                    if (current.Function is InternalFunction)
                    {
                        if (Pending == null && Prepare(current.Function)) break;
                        Result.Instructions++;
                        Dispatch(current.Function);
                    }
                    else
                    {
                        Result.Instructions++;
                        var code = (CompiledFunction)current.Function;
                        var op = code.Instructions[current.IP];
                        if (op.Op == OpCode.Call && vm.CallStackDepth >= frameLimit)
                            throw new BackendFault("STACK", "Call stack limit exceeded.", ErrorSource.Resource);
                        memory.Step(current, op);
                        if (op.Op == OpCode.Call) caller = current;
                    }
                    if (State == RunState.Running && vm.ActiveFrame == null)
                    {
                        if (initializing)
                        {
                            // Reset 会清空已赋值的全局对象，初始化完成后直接压入入口帧。
                            initializing = false;
                            vm.Call(image.Entry);
                            memory.Enter(vm.ActiveFrame);
                        }
                        else
                        {
                            if (!image.Entry.FunctionType.ReturnType.IsVoid) Result.ExitCode = (int)vm.Stack[vm.SP - 1];
                            Finish(RunState.Completed);
                        }
                    }
                }
            }
            catch (BackendFault e) { Fail(e); }
            catch (DivideByZeroException) { Fail(new BackendFault("DIV_ZERO", "Division by zero.")); }
            catch (OverflowException) { Fail(new BackendFault("OVERFLOW", "Arithmetic overflow.")); }
            catch (ExecutionException e) { Fail(new BackendFault("EXECUTION", e.Message)); }
            catch (Exception e) { Fail(new BackendFault("MACHINE", "Execution environment failed: " + e.Message, ErrorSource.Compiler)); }
            finally { library?.Flush(); advancing = false; }
        }

        private bool Prepare(BaseFunction function)
        {
            if (!image.Calls.TryGetValue(function, out site))
                throw new BackendFault("UNBOUND", "Unregistered function: " + function.Name, ErrorSource.Configuration);
            if (!functions.TryGetValue(site.Name, out binding)) return false;
            CheckRegistration();
            Pending = EventSnapshot.Create(vm, memory, site, caller, binding,
                Result.RunId, ++sequence, Interlocked.Increment(ref nextId));
            if (binding.IsEvent && (step || breakpoints.Contains(Pending.File + ":" + Pending.Line)))
            {
                State = RunState.Breakpoint;
                return true;
            }
            return false;
        }

        private void CheckRegistration()
        {
            try
            {
                if (binding.IsAvailable != null && !binding.IsAvailable())
                    throw External("UNLOADED", "External module is unavailable.");
            }
            catch (BackendFault) { throw; }
            catch (Exception e) { throw External("EXTERNAL", e.Message); }
        }

        private void Dispatch(BaseFunction function)
        {
            if (binding == null)
            {
                var value = library.Invoke(site.Name, function.FunctionType);
                if (State == RunState.Running) Return(value);
                return;
            }
            CheckRegistration();
            var call = binding;
            var evt = Pending;
            try
            {
                if (call.Mode == CallMode.Async)
                {
                    State = RunState.Waiting;
                    waitingId = evt.RequestId;
                    elapsed = 0;
                }
                publish?.Invoke(evt);
                if (Pending != evt) return;
                if (call.Mode == CallMode.Sync && call.Invoke == null)
                    throw External("UNBOUND", "Missing synchronous binding.");
                int value = call.Invoke?.Invoke(evt) ?? 0;
                if (Pending == evt && call.Mode != CallMode.Async) WriteBack(value);
            }
            catch (BackendFault) { throw; }
            catch (Exception e) { throw External("EXTERNAL", e.Message); }
        }

        // 只在真实调用处让出一次。继续时仍是同一帧，下一循环迭代重新判定断点。
        public void Resume(bool step)
        {
            if (State != RunState.Breakpoint && State != RunState.Running && State != RunState.Waiting) return;
            this.step = step;
            if (State == RunState.Breakpoint) State = RunState.Running;
        }

        public bool Complete(long requestId, int result, string error = null)
        {
            if (State != RunState.Waiting || requestId == 0 || waitingId != requestId) return false;
            waitingId = 0;
            try
            {
                CheckRegistration();
                if (!string.IsNullOrEmpty(error)) throw External("EXTERNAL", error);
                WriteBack(result);
                State = RunState.Running;
            }
            catch (BackendFault e) { Fail(e); }
            catch (Exception e) { Fail(External("EXTERNAL", e.Message)); }
            return true;
        }

        private void WriteBack(int result)
        {
            EventSnapshot.Apply(vm, memory, binding, Pending);
            if (vm.ActiveFrame.Function.FunctionType.ReturnType is CFloatType number)
            {
                if (number.Bits == 32) Return((float)result);
                else Return((double)result);
            }
            else Return(result);
        }

        private void Return(Value result)
        {
            bool hasResult = !vm.ActiveFrame.Function.FunctionType.ReturnType.IsVoid;
            if (hasResult) vm.Push(result);
            vm.Return();
            if (hasResult) memory.RegisterResult(site.Name);
            Pending = null;
            site = null;
            binding = null;
        }

        private BackendFault External(string code, string reason)
        {
            string name = site?.Name ?? "";
            var fault = new BackendFault(code, name + ": " + reason, ErrorSource.External);
            fault.Diagnostic.Function = name;
            return fault;
        }

        private void Fail(BackendFault fault)
        {
            if (vm == null) return;
            var d = fault.Diagnostic;
            if (site != null) BackendFault.Locate(d, site.Location);
            if (string.IsNullOrEmpty(d.Function)) d.Function = site?.Name ?? functionName ?? "";
            Result.Diagnostics.Add(d);
            Finish(RunState.Failed);
        }

        private void Finish(RunState state)
        {
            if (vm == null || finishing) return;
            finishing = true;
            State = state;
            long cancel = waitingId;
            waitingId = 0;
            if (cancel != 0)
            {
                try { binding.Cancel?.Invoke(cancel); }
                catch (Exception e) { Result.Diagnostics.Add(External("CANCEL", e.Message).Diagnostic); }
            }
            if (Result.HeapBytes > 0)
                Result.Diagnostics.Add(new Diagnostic { Code = "LEAK", Warning = true,
                    Message = Result.HeapBytes + " heap bytes were not freed.", Source = ErrorSource.Program });
            IdentifyDiagnostics();
            library.Flush();
            Pending = null;
            publish = null;
            binding = null;
            site = null;
            caller = null;
            functions.Clear();
            vm = null;
            image = null;
            memory = null;
            library = null;
            release(this);
        }

        public void Stop() => Finish(RunState.Stopped);
        public void Dispose() => Stop();
    }
}
