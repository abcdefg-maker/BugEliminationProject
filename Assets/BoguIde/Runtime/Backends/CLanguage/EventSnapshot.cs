/*
 * @Author: your name
 * @Description: 按编译器解析的作用域读取调试快照，传递参数副本并复核写权限。
 * @Date: 2026-12-15 12:03:00
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using Bogu.Ide.Contracts;
using global::CLanguage;
using global::CLanguage.Compiler;
using global::CLanguage.Interpreter;
using global::CLanguage.Types;

namespace Bogu.Ide.CLanguage
{
    internal static class EventSnapshot
    {
        internal static ExecutionEvent Create(CInterpreter vm, VirtualMemory memory, CallSite site,
            ExecutionFrame caller, FunctionSpec spec, long run, long sequence, long request)
        {
            var args = vm.ActiveFrame.Function.FunctionType.Parameters;
            var evt = new ExecutionEvent {
                RunId = run, RequestId = request, Sequence = sequence, Name = site.Name,
                Function = caller.Function.Name, File = site.Location.Document.Path,
                Line = site.Location.Line, Column = Math.Max(1, site.Location.Column - (site.Location.Line == 1 ? 1 : 0)),
                Arguments = new int[args.Count], Numbers = new double[args.Count], Strings = new string[args.Count]
            };
            for (int i = 0; i < args.Count; i++)
            {
                int slot = vm.ActiveFrame.FP + args[i].Offset;
                CType type = args[i].ParameterType;
                if (type.IsPointer || type is CArrayType)
                {
                    int size = i < spec.Lengths.Length ? spec.Lengths[i] : 0;
                    bool writable = i < spec.Writable.Length && spec.Writable[i];
                    if (size == -1 && !writable) evt.Strings[i] = memory.ReadString(i);
                    else
                    {
                        if (size <= 0 || size > 65536)
                            throw new BackendFault("BUFFER", "A bounded pointer parameter is required.", ErrorSource.Configuration);
                        memory.CheckArgument(i, size, writable);
                        Copy(vm, evt, i, (int)vm.Stack[slot], size);
                    }
                }
                else if (type is CStructType) Copy(vm, evt, i, slot, type.NumValues);
                else
                {
                    double value = Number(vm.Stack[slot], type);
                    evt.Arguments[i] = (int)value;
                    evt.Numbers[i] = value;
                }
            }

            if (!spec.IsEvent) return evt;
            foreach (var pair in site.Visible)
            {
                var variable = pair.Value;
                int address = variable.Address + (variable.Scope == VariableScope.Global ? 0 : caller.FP);
                if (address <= 0 || address >= vm.SP) continue;
                evt.Types[pair.Key] = variable.VariableType.ToString();
                int remaining = 64;
                evt.Variables[pair.Key] = Display(vm.Stack, address, variable.VariableType, ref remaining);
            }
            return evt;
        }

        private static void Copy(CInterpreter vm, ExecutionEvent evt, int index, int start, int size)
        {
            var values = new int[size];
            for (int j = 0; j < size; j++) values[j] = (int)vm.Stack[start + j];
            evt.Buffers[index] = values;
        }

        internal static void Apply(CInterpreter vm, VirtualMemory memory, FunctionSpec spec, ExecutionEvent evt)
        {
            var parameters = vm.ActiveFrame.Function.FunctionType.Parameters;
            for (int i = 0; i < parameters.Count && i < spec.Writable.Length; i++)
            {
                if (!spec.Writable[i]) continue;
                if (!parameters[i].ParameterType.IsPointer || !evt.Buffers.TryGetValue(i, out var buffer) ||
                    buffer == null || i >= spec.Lengths.Length || buffer.Length != spec.Lengths[i])
                    throw new BackendFault("BUFFER", "Invalid write-back buffer.", ErrorSource.External);
                memory.CheckArgument(i, buffer.Length, true);
                int address = (int)vm.Stack[vm.ActiveFrame.FP + parameters[i].Offset];
                for (int j = 0; j < buffer.Length; j++) vm.Stack[address + j] = buffer[j];
            }
        }

        internal static double Number(Value value, CType type)
        {
            if (type is CFloatType fp) return fp.Bits == 32 ? (float)value : (double)value;
            if (type is CIntType integer)
            {
                bool unsigned = integer.Signedness == Signedness.Unsigned;
                int size = integer.GetByteSize(MachineInfo.Windows32);
                if (size == 1) return unsigned ? (int)(byte)value : (sbyte)value;
                if (size == 2) return unsigned ? (int)(ushort)value : (short)value;
                if (size == 8) return unsigned ? (double)(ulong)value : (long)value;
                if (unsigned) return (uint)value;
            }
            return (int)value;
        }

        private static string Display(Value[] stack, int index, CType type, ref int remaining)
        {
            if (--remaining < 0) return "…";
            if (type is CArrayType array)
            {
                var values = new List<string>();
                int count = array.Length ?? 0;
                for (int i = 0; i < count && remaining > 0; i++)
                    values.Add(Display(stack, index + i * array.ElementType.NumValues, array.ElementType, ref remaining));
                if (values.Count != count) values.Add("…");
                return "[" + string.Join(", ", values) + "]";
            }
            if (type is CStructType structure)
            {
                var members = new List<string>();
                foreach (var m in structure.Members)
                {
                    if (remaining <= 0) { members.Add("…"); break; }
                    if (!(m is CStructField)) continue;
                    members.Add(m.Name + "=" + Display(stack, index, m.MemberType, ref remaining));
                    index += m.MemberType.NumValues;
                }
                return "{" + string.Join(", ", members) + "}";
            }
            if (type.IsPointer) return (int)stack[index] == 0 ? "NULL" : "<pointer>";
            if (type is CBoolType) return (byte)stack[index] != 0 ? "true" : "false";
            return Number(stack[index], type).ToString(CultureInfo.InvariantCulture);
        }
    }
}
