/*
 * @Author: your name
 * @Description: 在真实指令路径检查对象范围、指针生存期及堆分配，区分字节与虚拟值槽。
 * @Date: 2026-12-15 12:03:00
 */
using System;
using System.Collections.Generic;
using System.Text;
using Bogu.Ide.Contracts;
using global::CLanguage;
using global::CLanguage.Interpreter;
using global::CLanguage.Types;

namespace Bogu.Ide.CLanguage
{
    internal sealed class VirtualMemory
    {
        internal const int StackSize = 16384;

        // 对象身份随分配变化。即使相同地址再次分配，旧指针仍指向已失效的对象。
        private sealed class Region
        {
            internal int Start, Length, Bytes;
            internal bool ReadOnly, Invalid, Global;
            internal Region Parent;
            internal CType Type;
        }

        private readonly CInterpreter vm;
        private readonly RunResult result;
        private readonly Region[] objects;
        private readonly Region[] origins;
        private readonly Stack<List<Region>> frames = new Stack<List<Region>>();
        private readonly List<Region> heap = new List<Region>();
        private readonly int heapLimit;

        internal VirtualMemory(CInterpreter vm, RunResult result)
        {
            this.vm = vm;
            this.result = result;
            objects = new Region[vm.Stack.Length];
            origins = new Region[vm.Stack.Length];
            heapLimit = vm.Stack.Length - StackSize;
            foreach (var global in vm.Executable.Globals)
            {
                if (global.Name == "__zero__") continue;
                Register(global.StackOffset, global.VariableType, global.InitialValue != null).Global = true;
            }
        }

        private Region Register(int start, CType type, bool readOnly)
        {
            int count = type.NumValues;
            if (start <= 0 || count <= 0 || start > StackSize - count) throw StackLimit();
            var region = new Region { Start = start, Length = count, ReadOnly = readOnly, Type = type };
            for (int i = start; i < start + count; i++) objects[i] = region;
            return region;
        }

        private static BackendFault StackLimit()
        {
            return new BackendFault("STACK", "Virtual stack size exceeded.", ErrorSource.Resource);
        }

        internal void Enter(ExecutionFrame frame)
        {
            if (!(frame.Function is CompiledFunction code)) return;
            if (vm.SP < frame.FP || vm.SP >= StackSize) throw StackLimit();
            var scope = new List<Region>();
            frames.Push(scope);
            foreach (var arg in code.FunctionType.Parameters)
                scope.Add(Register(frame.FP + arg.Offset, arg.ParameterType, false));
            foreach (var local in code.LocalVariables)
            {
                int start = frame.FP + local.StackOffset;
                var region = Register(start, local.VariableType, false);
                scope.Add(region);
                Array.Clear(vm.Stack, start, region.Length);
                Array.Clear(origins, start, region.Length);
            }
        }

        private void Leave()
        {
            foreach (var region in frames.Pop())
            {
                region.Invalid = true;
                Array.Clear(objects, region.Start, region.Length);
            }
        }

        private Region Find(int address)
        {
            return address > 0 && address < objects.Length ? objects[address] : null;
        }

        private Region Check(int address, int count, bool write, Region origin)
        {
            var region = origin;
            if (region == null || region.Invalid || (region.Parent != null && region.Parent.Invalid) || count <= 0 || address < region.Start ||
                count > region.Length || address - region.Start > region.Length - count)
                throw new BackendFault("MEMORY", "Invalid, expired or out-of-bounds memory access.");
            if (write && region.ReadOnly)
                throw new BackendFault("READ_ONLY", "Attempt to modify read-only memory.");
            return region;
        }

        internal void CheckArgument(int index, int count, bool write)
        {
            var frame = vm.ActiveFrame;
            int slot = frame.FP + frame.Function.FunctionType.Parameters[index].Offset;
            Check((int)vm.Stack[slot], count, write, origins[slot]);
        }

        internal string ReadString(int index)
        {
            var frame = vm.ActiveFrame;
            int slot = frame.FP + frame.Function.FunctionType.Parameters[index].Offset;
            int address = (int)vm.Stack[slot];
            var region = Check(address, 1, false, origins[slot]);
            int end = region.Start + region.Length;
            int pos = address;
            while (pos < end && (byte)vm.Stack[pos] != 0) pos++;
            if (pos == end) throw new BackendFault("STRING", "Unterminated string.");
            byte[] bytes = new byte[pos - address];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)vm.Stack[address + i];
            return Encoding.UTF8.GetString(bytes);
        }

        // 解释器每个标量占一个 Value，malloc 的字节上限按照接收指针的元素类型换算。
        private void Assign(int address, Region origin)
        {
            origins[address] = origin;
            if (origin == null || origin.Bytes == 0 || origin.Type != null) return;
            var pointer = objects[address]?.Type as CPointerType;
            if (pointer == null || pointer.InnerType.IsVoid) return;
            CType type = pointer.InnerType;
            int size = ByteSize(type);
            if (size <= 0) return;
            origin.Type = type;
            origin.Length = (int)((long)origin.Bytes / size * type.NumValues);
        }

        private int ByteSize(CType type)
        {
            if (type is CIntType integer) return integer.GetByteSize(vm.Executable.MachineInfo);
            if (type is CFloatType number) return number.Bits / 8;
            if (type is CBoolType) return 1;
            if (type is CArrayType array) return checked((array.Length ?? 0) * ByteSize(array.ElementType));
            if (type is CStructType structure)
            {
                int sum = 0;
                foreach (var member in structure.Members)
                    if (member is CStructField field) sum = checked(sum + ByteSize(field.MemberType));
                return sum;
            }
            return 4;
        }

        // 0.23.230 在外层 Step 和内部指令各减一次 CpuSpeed。每次恰好解释一条指令。
        internal void Step(ExecutionFrame frame, Instruction instruction)
        {
            int sp = vm.SP;
            if (sp < 1 || sp >= StackSize) throw StackLimit();
            int arg = (int)instruction.X;
            var op = instruction.Op;
            var stack = vm.Stack;
            switch (op)
            {
                case OpCode.LoadConstant:
                    origins[sp] = arg > 0 && arg < StackSize && objects[arg]?.Start == arg && objects[arg].Global ? objects[arg] : null;
                    break;
                case OpCode.LoadFramePointer: origins[sp] = null; break;
                case OpCode.Dup: origins[sp] = origins[sp - 1]; break;
                case OpCode.LoadGlobal: origins[sp] = origins[arg]; break;
                case OpCode.LoadLocal:
                case OpCode.LoadArg: origins[sp] = origins[frame.FP + arg]; break;
                case OpCode.StoreGlobal: Assign(arg, origins[sp - 1]); break;
                case OpCode.StoreLocal:
                case OpCode.StoreArg: Assign(frame.FP + arg, origins[sp - 1]); break;
                case OpCode.OffsetPointer:
                    int offset = (int)stack[sp - 2];
                    if (frame.IP > 0 && ((CompiledFunction)frame.Function).Instructions[frame.IP - 1].Op == OpCode.LoadFramePointer)
                        origins[sp - 2] = Find(frame.FP + offset);
                    else
                    {
                        var parent = origins[sp - 2];
                        if (parent == null)
                            throw new BackendFault("MEMORY", "Offset from a null or invalid pointer.");
                        if (parent.Type is CArrayType array && array.ElementType is CArrayType row &&
                            frame.IP > 0 && ((CompiledFunction)frame.Function).Instructions[frame.IP - 1].Op == OpCode.MultiplyInt32)
                        {
                            int start = checked(offset + (int)stack[sp - 1]);
                            Check(start, row.NumValues, false, parent);
                            origins[sp - 2] = new Region { Start = start, Length = row.NumValues, Type = row,
                                Parent = parent.Parent ?? parent, ReadOnly = parent.ReadOnly };
                        }
                    }
                    break;
                case OpCode.LoadPointer:
                case OpCode.StorePointer:
                    int ptr = (int)stack[sp - 1];
                    Check(ptr, 1, op == OpCode.StorePointer, origins[sp - 1]);
                    if (op == OpCode.LoadPointer) origins[sp - 1] = origins[ptr];
                    else Assign(ptr, origins[sp - 2]);
                    break;
                case OpCode.CallVirtual:
                    throw new BackendFault("VIRTUAL_CALL", "Virtual methods are not supported.");
                case OpCode.Return:
                    var origin = origins[sp - 1];
                    vm.Step(2);
                    Leave();
                    if (!frame.Function.FunctionType.ReturnType.IsVoid) origins[vm.SP - 1] = origin;
                    return;
                default:
                    if (op >= OpCode.AddInt8 && op <= OpCode.BinaryOrFloat64 &&
                        op != OpCode.AddUInt32 && op != OpCode.SubtractUInt32)
                        origins[sp - 2] = null;
                    break;
            }
            vm.Step(2);
            if (op == OpCode.Call) Enter(vm.ActiveFrame);
        }

        internal void RegisterResult(string name)
        {
            if (vm.SP < 1) return;
            if (name == "malloc" || name == "calloc" || name == "realloc" ||
                name == "strcpy" || name == "strcat" || name == "fgets" ||
                name == "memset" || name == "memcpy" || name == "memmove")
                origins[vm.SP - 1] = Find((int)vm.Stack[vm.SP - 1]);
            else origins[vm.SP - 1] = null;
        }

        // 内存库按字节计数。只允许完整值槽操作，避免将半个整数错误当成一个槽。
        internal void MemoryOperation(string name, int destination, int source, int bytes)
        {
            if (bytes == 0) return;
            int count = CheckBytes(0, destination, bytes, true);
            if (name == "memset")
            {
                int width = bytes / count;
                ulong pattern = 0;
                for (int n = 0; n < width; n++) pattern = (pattern << 8) | (byte)source;
                for (int i = 0; i < count; i++) vm.Stack[destination + i] = pattern;
                Array.Clear(origins, destination, count);
            }
            else
            {
                if (count != CheckBytes(1, source, bytes, false))
                    throw new BackendFault("MEMORY", "Incompatible memory element widths.");
                if (name == "memcpy" && Math.Abs(source - destination) < count)
                    throw new BackendFault("MEMORY", "Overlapping memcpy regions.");
                Array.Copy(vm.Stack, source, vm.Stack, destination, count);
                Array.Copy(origins, source, origins, destination, count);
            }
        }

        private int CheckBytes(int argument, int address, int bytes, bool write)
        {
            CheckArgument(argument, 1, write);
            var type = objects[address].Type;
            while (type is CArrayType array) type = array.ElementType;
            int width = type == null ? 1 : ByteSize(type);
            if (type is CStructType || width < 1 || bytes < 0 || bytes % width != 0)
                throw new BackendFault("MEMORY", "Expected a whole number of scalar values.");
            int count = bytes / width;
            CheckArgument(argument, count, write);
            return count;
        }

        internal int Allocate(long bytes)
        {
            if (bytes < 1 || bytes > heapLimit - result.HeapBytes) return 0;
            int index = 0, start = StackSize;
            while (index < heap.Count && heap[index].Start - start < bytes)
            {
                start = heap[index].Start + heap[index].Bytes;
                index++;
            }
            if (start + bytes > vm.Stack.Length) return 0;
            var region = new Region { Start = start, Bytes = (int)bytes, Length = (int)bytes };
            heap.Insert(index, region);
            for (int i = start; i < start + bytes; i++) objects[i] = region;
            Array.Clear(vm.Stack, start, (int)bytes);
            Array.Clear(origins, start, (int)bytes);
            result.HeapBytes += (int)bytes;
            return start;
        }

        private Region Allocation(int address)
        {
            var region = Find(address);
            int slot = vm.ActiveFrame.FP + vm.ActiveFrame.Function.FunctionType.Parameters[0].Offset;
            if (region == null || region.Start != address || region.Bytes == 0 || region.Invalid ||
                (origins[slot] != null && region != origins[slot]))
                throw new BackendFault("FREE", "Invalid pointer or duplicate free.");
            return region;
        }

        internal void Free(int address)
        {
            if (address == 0) return;
            var region = Allocation(address);
            region.Invalid = true;
            Array.Clear(objects, region.Start, region.Bytes);
            result.HeapBytes -= region.Bytes;
            heap.Remove(region);
        }

        internal int Reallocate(int address, int bytes)
        {
            if (address == 0) return Allocate(bytes);
            var old = Allocation(address);
            if (bytes == 0) { Free(address); return 0; }
            if (bytes < 0 || bytes > heapLimit - result.HeapBytes + old.Bytes) return 0;
            int copy = Math.Min(old.Bytes, bytes);
            var values = new Value[copy];
            var pointers = new Region[copy];
            Array.Copy(vm.Stack, address, values, 0, copy);
            Array.Copy(origins, address, pointers, 0, copy);
            Free(address);
            int next = Allocate(bytes);
            if (next == 0)
            {
                // 碎片导致不能扩展时，原对象和旧指针的有效性必须保持。
                old.Invalid = false;
                heap.Insert(heap.FindAll(r => r.Start < address).Count, old);
                for (int i = address; i < address + old.Bytes; i++) objects[i] = old;
                result.HeapBytes += old.Bytes;
                return 0;
            }
            Array.Copy(values, 0, vm.Stack, next, copy);
            Array.Copy(pointers, 0, origins, next, copy);
            return next;
        }
    }
}
