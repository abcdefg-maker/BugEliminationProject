/*
 * @Author: your name
 * @Description: 提供不访问宿主资源的标准库子集，按调用点参数生成真实函数签名。
 * @Date: 2026-12-15 12:04:00
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Bogu.Ide.Contracts;
using global::CLanguage;
using global::CLanguage.Interpreter;
using global::CLanguage.Types;

namespace Bogu.Ide.CLanguage
{
    internal sealed partial class StandardLibrary
    {
        private static readonly Dictionary<string,int> Arity = new Dictionary<string,int> {
            { "printf", -1 }, { "fprintf", -2 }, { "scanf", -1 }, { "getchar", 0 }, { "putchar", 1 },
            { "puts", 1 }, { "fputs", 2 }, { "fgets", 3 },
            { "atoi", 1 }, { "atol", 1 }, { "atof", 1 }, { "rand", 0 }, { "srand", 1 },
            { "malloc", 1 }, { "calloc", 2 }, { "realloc", 2 }, { "free", 1 },
            { "strlen", 1 }, { "strcmp", 2 }, { "strncmp", 3 }, { "strcpy", 2 }, { "strcat", 2 },
            { "abs", 1 }, { "fabs", 1 }, { "sqrt", 1 }, { "pow", 2 }, { "sin", 1 }, { "cos", 1 },
            { "tan", 1 }, { "log", 1 }, { "exp", 1 }, { "floor", 1 }, { "ceil", 1 }, { "round", 1 },
            { "fmod", 2 }, { "fmax", 2 }, { "fmin", 2 }
        };
        private static readonly HashSet<string> Floating = new HashSet<string> {
            "atof", "fabs", "sqrt", "pow", "sin", "cos", "tan", "log", "exp", "floor", "ceil",
            "round", "fmod", "fmax", "fmin"
        };
        private readonly CInterpreter vm;
        private readonly VirtualMemory memory;
        private readonly RunResult result;
        private readonly string input;
        private readonly int outputLimit;
        private readonly Action<bool, string> output;
        private Random random = new Random(1);
        private int position;

        internal StandardLibrary(CInterpreter vm, VirtualMemory memory, RunRequest request, RunResult result)
        {
            this.vm = vm;
            this.memory = memory;
            this.result = result;
            input = request.Input ?? "";
            outputLimit = Math.Min(262144, Math.Max(0, request.MaxOutput));
            output = request.OnOutput;
        }

        internal static bool Has(string name) => Arity.ContainsKey(name);

        internal static CFunctionType Resolve(CallSite site, CType[] arguments, Report report)
        {
            string name = site.Name;
            int count = Arity[name];
            if (arguments.Length > 64 || (count >= 0 ? arguments.Length != count : arguments.Length < -count))
                report.Error(2064, site.Location, site.Location, "Wrong argument count for " + name + ".");
            // 地址在该 VM 内是整数值槽。以整数承接分配结果，避免原库拒绝 void* 到 T*。
            CType resultType = CBasicType.SignedInt;
            if (Floating.Contains(name)) resultType = CBasicType.Double;
            if (name == "free" || name == "srand") resultType = CType.Void;
            if (name == "strcpy" || name == "strcat" || name == "fgets") resultType = CBasicType.SignedChar.Pointer;
            var type = new CFunctionType(resultType, false, null);
            for (int i = 0; i < arguments.Length; i++)
            {
                var arg = arguments[i];
                if (arg is CArrayType) arg = arg.Pointer;
                if (arg.NumValues != 1 || (name == "scanf" && !arg.IsPointer))
                    report.Error(2064, site.Location, site.Location, "Invalid argument for " + name + ".");
                type.AddParameter("arg" + i, arg, null);
            }
            return type;
        }

        private int Int(int i) => (int)vm.ReadArg(i);
        private double Number(int i) => EventSnapshot.Number(vm.ReadArg(i),
            vm.ActiveFrame.Function.FunctionType.Parameters[i].ParameterType);

        internal Value Invoke(string name, CFunctionType type)
        {
            switch (name)
            {
                case "printf": return Print(0, type, false);
                case "fprintf": return Print(1, type, IsErrorStream(Int(0)));
                case "scanf": return Scan(type);
                case "puts": return Write(memory.ReadString(0) + "\n", false);
                case "fputs": return Write(memory.ReadString(0), IsErrorStream(Int(1)));
                case "putchar":
                    byte value = (byte)Int(0);
                    Write(((char)value).ToString(), false);
                    return (int)value;
                case "getchar": return position >= input.Length ? -1 : (int)input[position++];
                case "fgets":
                    if (Int(2) != 0 || position >= input.Length || Int(1) <= 0) return 0;
                    int start = position;
                    while (position < input.Length && position - start < Int(1) - 1)
                        if (input[position++] == '\n') break;
                    WriteString(0, input.Substring(start, position - start));
                    return Int(0);
                case "atoi":
                case "atol":
                    string prefix = Regex.Match(memory.ReadString(0).TrimStart(), @"^[+-]?[0-9]+").Value;
                    int.TryParse(prefix, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
                    return number;
                case "atof":
                    double.TryParse(Real.Match(memory.ReadString(0).TrimStart()).Value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var floating);
                    return floating;
                case "rand": return random.Next(32768);
                case "srand": random = new Random(Int(0)); return 0;
                case "strlen": return Encoding.UTF8.GetByteCount(memory.ReadString(0));
                case "strcmp": return string.CompareOrdinal(memory.ReadString(0), memory.ReadString(1));
                case "strncmp": return string.CompareOrdinal(memory.ReadString(0), 0, memory.ReadString(1), 0,
                    Math.Max(0, Int(2)));
                case "strcpy": WriteString(0, memory.ReadString(1)); return Int(0);
                case "strcat": WriteString(0, memory.ReadString(0) + memory.ReadString(1)); return Int(0);
                case "malloc": return memory.Allocate(Int(0));
                case "calloc": return memory.Allocate((long)(uint)Int(0) * (uint)Int(1));
                case "free": memory.Free(Int(0)); return 0;
                case "realloc": return memory.Reallocate(Int(0), Int(1));
                case "abs": return Math.Abs(Int(0));
                case "fabs": return Math.Abs(Number(0));
                case "sqrt": return Math.Sqrt(Number(0));
                case "pow": return Math.Pow(Number(0), Number(1));
                case "sin": return Math.Sin(Number(0));
                case "cos": return Math.Cos(Number(0));
                case "tan": return Math.Tan(Number(0));
                case "log": return Math.Log(Number(0));
                case "exp": return Math.Exp(Number(0));
                case "floor": return Math.Floor(Number(0));
                case "ceil": return Math.Ceiling(Number(0));
                case "round": return Math.Round(Number(0), MidpointRounding.AwayFromZero);
                case "fmod": return Number(0) % Number(1);
                case "fmax": return Math.Max(Number(0), Number(1));
                case "fmin": return Math.Min(Number(0), Number(1));
                default: throw new BackendFault("UNBOUND", "Unsupported function: " + name);
            }
        }

        private static bool IsErrorStream(int stream)
        {
            if (stream != 1 && stream != 2) throw new BackendFault("STREAM", "Invalid output stream.");
            return stream == 2;
        }

        private void WriteString(int argument, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            memory.CheckArgument(argument, bytes.Length + 1, true);
            int address = Int(argument);
            for (int i = 0; i < bytes.Length; i++) vm.Stack[address + i] = bytes[i];
            vm.Stack[address + bytes.Length] = 0;
        }

        private int Write(string text, bool error)
        {
            int left = outputLimit - result.Output.Length - result.ErrorOutput.Length;
            string accepted = text.Length <= left ? text : text.Substring(0, left);
            if (accepted.Length > 0)
            {
                if (error) result.ErrorOutput += accepted;
                else result.Output += accepted;
                try { output?.Invoke(error, accepted); }
                catch (Exception e) { throw new BackendFault("OUTPUT", "Output callback failed: " + e.Message, ErrorSource.External); }
            }
            if (accepted.Length != text.Length)
                throw new BackendFault("OUTPUT_LIMIT", "Output limit exceeded.", ErrorSource.Resource);
            return Encoding.UTF8.GetByteCount(text);
        }
    }
}
