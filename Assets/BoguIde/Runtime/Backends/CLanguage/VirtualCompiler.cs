/*
 * @Author: your name
 * @Description: 建立跨文件编译清单，并在 CLanguage 解析符号时绑定调用位置和可见变量。
 * @Date: 2026-12-15 12:02:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;
using global::CLanguage;
using global::CLanguage.Compiler;
using global::CLanguage.Interpreter;
using global::CLanguage.Parser;
using global::CLanguage.Syntax;
using global::CLanguage.Types;

namespace Bogu.Ide.CLanguage
{
    internal sealed class CallSite
    {
        internal string Name;
        internal Location Location;
        internal readonly Dictionary<string, ResolvedVariable> Visible = new Dictionary<string, ResolvedVariable>();
    }

    internal sealed class VirtualCompiler : MachineInfo
    {
        private readonly ProgramImage image = new ProgramImage();
        private readonly Dictionary<string, CallSite> sites = new Dictionary<string, CallSite>();
        private readonly Dictionary<string, string> signatures = new Dictionary<string, string>();
        private readonly Dictionary<string, string> declarations = new Dictionary<string, string>();
        private readonly Dictionary<string, bool[]> permissions = new Dictionary<string, bool[]>();
        private readonly Dictionary<string, Expression> sizes = new Dictionary<string, Expression>();
        private readonly HashSet<string> symbols = new HashSet<string>();
        private readonly Report.SavedPrinter printer = new Report.SavedPrinter();
        private readonly Report report;

        private VirtualCompiler()
        {
            SystemHeadersCode.Clear();
            report = new Report(printer);
        }

        internal static ProgramImage Build(RunRequest request, RunResult result)
        {
            return new VirtualCompiler().Compile(request, result);
        }

        private ProgramImage Compile(RunRequest request, RunResult result)
        {
            foreach (var spec in request.Functions)
            {
                if (string.IsNullOrWhiteSpace(spec.Name) || string.IsNullOrWhiteSpace(spec.Signature) ||
                    spec.Signature.Length > 1024 || signatures.ContainsKey(spec.Name) ||
                    StandardLibrary.Has(spec.Name) || spec.Name.StartsWith("__bogu_"))
                    throw new BackendFault("REGISTRATION", "Invalid or duplicate registration: " + spec.Name,
                        ErrorSource.Configuration);
                var prototype = spec.Signature.Trim().TrimEnd(';');
                var tokens = new LexedDocument(new Document(spec.Header, prototype), report).Tokens;
                int open = Array.FindIndex(tokens, t => t.Kind == '(');
                if (open < 2 || tokens[open - 1].Value as string != spec.Name ||
                    tokens.Count(t => t.Kind == ')') != 1 || tokens.Any(t => t.Kind == '{' || t.Kind == ';'))
                    throw new BackendFault("SIGNATURE", "Invalid external signature: " + spec.Name, ErrorSource.Configuration);
                permissions.Add(spec.Name, (bool[])spec.Writable.Clone());
                int parameter = 0;
                for (int p = open + 1; p < tokens.Length; p++)
                {
                    if (tokens[p].Kind == ',') parameter++;
                    if (tokens[p].Kind == TokenKind.CONST && parameter < spec.Writable.Length && spec.Writable[parameter])
                        throw new BackendFault("SIGNATURE", "Const parameter cannot be writable: " + spec.Name, ErrorSource.Configuration);
                }
                declarations.Add(spec.Name, Declaration(tokens, open));
                var fallback = new List<Token>(tokens);
                int close = fallback.FindIndex(open + 1, t => t.Kind == ')');
                if (close < 0) throw new BackendFault("SIGNATURE", "Malformed signature: " + spec.Name, ErrorSource.Configuration);
                NormalizeArrays(fallback, open + 1, close);
                signatures.Add(spec.Name, string.Join(" ", fallback.Select(t =>
                    t.Kind < 256 ? ((char)t.Kind).ToString() : t.Value?.ToString())));
            }

            var source = new VirtualSource(request, report);
            var compiler = new CCompiler(this, report);
            var prelude = new LexedDocument(new Document("_types.h", GeneratedHeaderCode), report).Tokens;
            int unit = 0;
            foreach (var path in request.Sources)
            {
                var body = source.Read(path);
                SourceRules.Prepare(body);
                Bind(body);
                var parser = new CParser();
                compiler.Add(parser.ParseTranslationUnit(report, "unit" + unit++, (p, relative) => null,
                    prelude, body.ToArray()));
                if (printer.ErrorsCount > 0) break;
            }
            if (printer.ErrorsCount == 0) image.Code = compiler.Compile();
            foreach (var message in printer.Messages)
            {
                string text = message.Text;
                foreach (var site in sites)
                    if (text.Contains(site.Key)) text = text.Replace(site.Key, site.Value.Name);
                var diagnostic = new Diagnostic {
                    Source = message.Code == 9000 ? ErrorSource.Compiler : ErrorSource.Program,
                    Code = "C" + message.Code.ToString("D4"), Message = text, Warning = message.IsWarning
                };
                BackendFault.Locate(diagnostic, message.Location);
                result.Diagnostics.Add(diagnostic);
            }
            if (printer.ErrorsCount > 0) return null;

            var functions = image.Code.Functions.OfType<CompiledFunction>().ToArray();
            // 原库可能把只有声明的函数解析为全局槽 0。禁止间接跳转，避免误调初始化函数。
            foreach (var function in functions)
            {
                var code = function.Instructions;
                for (int pc = 0; pc < code.Count; pc++)
                {
                    if (code[pc].Op != OpCode.Call) continue;
                    if (pc == 0 || code[pc - 1].Op != OpCode.LoadConstant)
                        throw new BackendFault("UNBOUND", "Unresolved function or unsupported indirect call in " + function.Name + ".");
                    int target = (int)code[pc - 1].X;
                    if (target < 0 || target >= image.Code.Functions.Count ||
                        image.Code.Functions[target].FunctionType.Parameters.Count != (int)code[pc].X)
                        throw new BackendFault("SIGNATURE", "Invalid function call in " + function.Name + ".");
                }
            }
            var duplicate = functions.GroupBy(f => f.Name).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
                throw new BackendFault("DUPLICATE", "Duplicate function definition: " + duplicate.Key);
            image.Entry = functions.SingleOrDefault(f => f.Name == request.Entry);
            if (image.Entry == null || image.Entry.FunctionType.Parameters.Count != 0 ||
                image.Entry.FunctionType.ReturnType.NumValues > 1)
                throw new BackendFault("ENTRY", "A parameterless entry point is required: " + request.Entry);
            image.Warnings = result.Diagnostics.Select(CLanguageBackend.Copy).ToArray();
            sites.Clear();
            sizes.Clear();
            permissions.Clear();
            symbols.Clear();
            return image;
        }

        // 比较类型、指针与数组声明；形参名称和空参数表的写法可以不同。
        private static string Declaration(IList<Token> tokens, int open)
        {
            int start = open - 1;
            while (start > 0 && tokens[start - 1].Kind != ';' && tokens[start - 1].Kind != '}') start--;
            var parts = new List<string>();
            for (int i = start; i < open - 1; i++)
                if (tokens[i].Kind != TokenKind.EXTERN) parts.Add(tokens[i].Kind < 256 ? ((char)tokens[i].Kind).ToString() : tokens[i].Value?.ToString());
            int first = open + 1;
            for (int i = first; i < tokens.Count; i++)
            {
                int kind = tokens[i].Kind;
                if (kind == ')') break;
                if (kind == ',') first = i + 1;
                if (kind == TokenKind.VOID && i + 1 < tokens.Count && tokens[i + 1].Kind == ')') continue;
                if (kind == TokenKind.IDENTIFIER && i > first && tokens[i - 1].Kind != TokenKind.STRUCT &&
                    i + 1 < tokens.Count && (tokens[i + 1].Kind == ')' || tokens[i + 1].Kind == ',' || tokens[i + 1].Kind == '['))
                    continue;
                parts.Add(kind < 256 ? ((char)kind).ToString() : tokens[i].Value?.ToString());
            }
            return string.Join(" ", parts).Replace("__bogu_tag_", "struct ");
        }

        // 仅替换调用处的词法单元，保持参数表达式、求值顺序、短路和原始位置。
        private void Bind(List<Token> tokens)
        {
            int braces = 0;
            for (int i = 0; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                if (tok.Kind == '{') braces++;
                if (tok.Kind == '}') braces--;
                if (tok.Kind == TokenKind.SIZEOF && i + 1 < tokens.Count)
                {
                    int end = i + 1;
                    if (tokens[end].Kind == '(') end = SourceRules.Match(tokens, end, '(', ')');
                    else if (tokens[end].Kind == '*' && end + 1 < tokens.Count) end++;
                    if (end <= i) continue;
                    var expression = CParser.TryParseExpression(report, tokens.GetRange(i, end - i + 1).ToArray());
                    if (expression == null) continue;
                    string key = "__bogu_size_" + sizes.Count;
                    sizes.Add(key, expression);
                    tokens.RemoveRange(i + 1, end - i);
                    tokens[i] = new Token(TokenKind.IDENTIFIER, key, tok.Location, tok.EndLocation);
                    continue;
                }
                if (tok.Kind != TokenKind.IDENTIFIER) continue;
                var name = (string)tok.Value;
                if (name.StartsWith("__bogu_call_") || name.StartsWith("__bogu_size_"))
                    throw new BackendFault("RESERVED", "Reserved identifier.", ErrorSource.Program, tok.Location);
                if (i + 1 >= tokens.Count || tokens[i + 1].Kind != '(')
                {
                    symbols.Add(name);
                    continue;
                }
                bool external = declarations.ContainsKey(name);
                if (!external && !StandardLibrary.Has(name)) continue;
                if (braces == 0 && i > 0 && tokens[i - 1].Kind != '=')
                {
                    int close = tokens.FindIndex(i + 2, t => t.Kind == ')');
                    if (close < 0 || close + 1 >= tokens.Count || tokens[close + 1].Kind != ';' ||
                        (external && Declaration(tokens, i + 1) != declarations[name]))
                        throw new BackendFault("DECLARATION", "Conflicting declaration for " + name + ".",
                            ErrorSource.Configuration, tok.Location);
                    if (external) NormalizeArrays(tokens, i + 2, close);
                    continue;
                }
                if (sites.Count >= 1024 || symbols.Count > 2048)
                    throw new BackendFault("SYMBOL_LIMIT", "Too many calls or symbols.", ErrorSource.Resource, tok.Location);
                string alias = "__bogu_call_" + sites.Count + "_";
                sites.Add(alias, new CallSite { Name = name, Location = tok.Location });
                tokens[i] = new Token(tok.Kind, alias, tok.Location, tok.EndLocation);
            }
        }

        // C 的数组形参按指针传递；第一个维度的长度取自运行时授权。
        private static void NormalizeArrays(List<Token> tokens, int start, int end)
        {
            for (int i = end - 1; i > start; i--)
            {
                if (tokens[i].Kind != '[') continue;
                int close = SourceRules.Match(tokens, i, '[', ']');
                if (close < 0) return;
                var tok = tokens[i];
                bool first = tokens[i - 1].Kind == TokenKind.IDENTIFIER;
                tokens.RemoveRange(i, close - i + 1);
                if (first) tokens.Insert(i - 1, new Token('*', null, tok.Location, tok.EndLocation));
            }
        }

        public override ResolvedVariable GetUnresolvedVariable(string name, CType[] argTypes, EmitContext context)
        {
            // 原库 sizeof 返回值槽数，教学环境使用声明类型对应的字节数，不求值操作数。
            if (sizes.TryGetValue(name, out var query))
            {
                CType operand;
                if (query is SizeOfTypeExpression named) operand = context.ResolveTypeName(named.TypeName);
                else if (query is SizeOfExpression value)
                {
                    var variable = value.Query as VariableExpression;
                    operand = variable != null && context.TryResolveVariable(variable.VariableName, null) == null ?
                        context.ResolveTypeName(variable.VariableName) : value.Query.GetEvaluatedCType(context);
                }
                else return null;
                return new ResolvedVariable(operand.GetByteSize(context), CBasicType.UnsignedLongInt);
            }
            if (!sites.TryGetValue(name, out var site) || argTypes == null) return null;
            EmitContext cursor = context;
            TranslationUnit unit = null;
            while (cursor != null && !(cursor is ExecutableContext))
            {
                if (cursor is TranslationUnitContext file) unit = file.TranslationUnit;
                cursor = cursor.ParentContext;
            }
            if (cursor == null) return null;
            var executable = ((ExecutableContext)cursor).Executable;
            CFunctionType type;
            if (signatures.TryGetValue(site.Name, out var prototype))
            {
                var declared = unit?.Functions.FirstOrDefault(f => f.Name == site.Name)?.FunctionType ??
                    new InternalFunction(this, prototype).FunctionType;
                if (argTypes.Length != declared.Parameters.Count)
                {
                    report.Error(2064, site.Location, site.Location, "Wrong argument count for " + site.Name + ".");
                    return null;
                }
                type = new CFunctionType(declared.ReturnType, false, null);
                for (int i = 0; i < argTypes.Length; i++)
                {
                    CType actual = argTypes[i];
                    CType parameter = declared.Parameters[i].ParameterType;
                    if (parameter.IsPointer)
                    {
                        if (!actual.IsPointer && !(actual is CArrayType))
                            report.Error(2064, site.Location, site.Location, "Pointer argument required by " + site.Name + ".");
                        CType target = ((CPointerType)parameter).InnerType;
                        CType source = actual is CArrayType vector ? vector.ElementType : (actual as CPointerType)?.InnerType;
                        while (source is CArrayType nested) source = nested.ElementType;
                        if (source != null && !target.IsVoid && !source.Equals(target))
                            report.Error(2064, site.Location, site.Location, "Incompatible pointer element in " + site.Name + ".");
                        bool[] writable = permissions[site.Name];
                        if (source != null && i < writable.Length && writable[i] &&
                            ((source.TypeQualifiers | actual.TypeQualifiers) & TypeQualifiers.Const) != 0)
                            report.Error(2064, site.Location, site.Location, "Cannot write a const argument in " + site.Name + ".");
                        if (actual is CArrayType array && array.ElementType is CArrayType)
                            parameter = new CPointerType(array.ElementType);
                    }
                    else if (actual.IsPointer || actual is CArrayType)
                        report.Error(2064, site.Location, site.Location, "Unexpected pointer argument to " + site.Name + ".");
                    type.AddParameter(declared.Parameters[i].Name, parameter, null);
                }
                foreach (var symbol in symbols)
                {
                    var resolved = context.TryResolveVariable(symbol, null);
                    if (resolved != null && (resolved.Scope == VariableScope.Local || resolved.Scope == VariableScope.Arg ||
                        resolved.Scope == VariableScope.Global)) site.Visible[symbol] = resolved;
                }
            }
            else type = StandardLibrary.Resolve(site, argTypes, report);

            // 函数对象本身没有业务回调。每次运行只从当前机器的注册表取绑定。
            var function = new InternalFunction(name, "", type);
            executable.Functions.Add(function);
            image.Calls.Add(function, site);
            return new ResolvedVariable(function, executable.Functions.Count - 1);
        }
    }
}
