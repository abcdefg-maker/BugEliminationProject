/*
 * @Author: your name
 * @Description: 在虚拟项目中展开头文件和宏，保留原始词法位置并限制展开量。
 * @Date: 2026-12-15 12:00:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.Contracts;
using global::CLanguage;
using global::CLanguage.Parser;
using global::CLanguage.Syntax;

namespace Bogu.Ide.CLanguage
{
    internal sealed class VirtualSource
    {
        internal static readonly Dictionary<string,string> Headers = new Dictionary<string,string> {
            { "stdio.h", "#define EOF (-1)\n#define stdout 1\n#define stderr 2\n#define stdin 0" },
            { "stdlib.h", "typedef unsigned int size_t;\n#define RAND_MAX 32767\n#define EXIT_SUCCESS 0\n#define EXIT_FAILURE 1" },
            { "string.h", "" },
            { "math.h", "#define M_PI 3.141592653589793\n#define M_E 2.718281828459045" },
            { "stdbool.h", "" },
            { "stdint.h", "typedef long long int64_t;\ntypedef unsigned long long uint64_t;" },
            { "limits.h", "#define CHAR_BIT 8\n#define CHAR_MIN (-128)\n#define CHAR_MAX 127\n#define UCHAR_MAX 255\n" +
                "#define SHRT_MIN (-32768)\n#define SHRT_MAX 32767\n#define USHRT_MAX 65535\n" +
                "#define INT_MIN (-2147483647-1)\n#define INT_MAX 2147483647\n#define UINT_MAX 4294967295u\n" +
                "#define LONG_MIN INT_MIN\n#define LONG_MAX INT_MAX\n#define ULONG_MAX UINT_MAX" }
        };

        private readonly Dictionary<string,string> files = new Dictionary<string,string>();
        private readonly Dictionary<string, Dictionary<string,string>> injected = new Dictionary<string,Dictionary<string,string>>();
        private readonly Dictionary<string, Token[]> defines = new Dictionary<string,Token[]>();
        private readonly Dictionary<string, string[]> parameters = new Dictionary<string, string[]>();
        private readonly HashSet<string> once = new HashSet<string>();
        private readonly string[] includes;
        private readonly Report report;
        private int remaining = 65536, generated = 65536;
        private int includeCount;

        internal VirtualSource(RunRequest request, Report report)
        {
            this.report = report;
            includes = request.IncludePaths;
            foreach (var pair in request.Files)
                if (pair.Key.EndsWith(".h", StringComparison.OrdinalIgnoreCase) || request.Sources.Contains(pair.Key))
                    files.Add(Normalize(pair.Key), pair.Value);

            // 生成声明保留在虚拟环境，已有手工声明在编译时复核签名。
            foreach (var spec in request.Functions)
            {
                if (string.IsNullOrWhiteSpace(spec.Header)) continue;
                string header = Normalize(spec.Header);
                if (Headers.ContainsKey(header))
                    throw new BackendFault("HEADER", "Cannot overwrite a standard header.", ErrorSource.Configuration);
                if (!files.ContainsKey(header))
                {
                    foreach (string prefix in includes)
                    {
                        if (string.IsNullOrEmpty(prefix)) continue;
                        string candidate = Normalize(prefix.TrimEnd('/') + "/" + header);
                        if (files.ContainsKey(candidate)) { header = candidate; break; }
                    }
                }
                if (!files.ContainsKey(header)) files.Add(header, "");
                if (!injected.TryGetValue(header, out var declarations))
                    injected[header] = declarations = new Dictionary<string,string>();
                declarations.Add(spec.Name, spec.Signature.Trim().TrimEnd(';') + ";");
            }
        }

        private static string Normalize(string path)
        {
            var parts = new List<string>();
            if (string.IsNullOrEmpty(path) || path.StartsWith("/") || path.Contains("\\") || path.Contains(":"))
                throw new BackendFault("PATH", "Invalid virtual path: " + path, ErrorSource.Configuration);
            foreach (var part in path.Split('/'))
            {
                if (part == "" || part == ".") continue;
                if (part != "..") parts.Add(part);
                else if (parts.Count != 0) parts.RemoveAt(parts.Count - 1);
                else throw new BackendFault("PATH", "Path escapes virtual root: " + path, ErrorSource.Configuration);
            }
            return string.Join("/", parts);
        }

        private string Resolve(string parent, string name, bool relative, Location loc)
        {
            if (name.StartsWith("/")) throw new BackendFault("INCLUDE", "Absolute include path.", ErrorSource.Program, loc);
            if (relative)
            {
                var local = Normalize(parent.Substring(0, parent.LastIndexOf('/') + 1) + name);
                if (files.ContainsKey(local)) return local;
            }
            if (Headers.ContainsKey(name)) return name;
            foreach (string prefix in includes)
            {
                string path = Normalize(string.IsNullOrEmpty(prefix) ? name : prefix.TrimEnd('/') + "/" + name);
                if (files.ContainsKey(path)) return path;
            }
            string root = Normalize(name);
            if (files.ContainsKey(root)) return root;
            throw new BackendFault("INCLUDE", "Virtual header not found: " + name, ErrorSource.Program, loc);
        }

        internal List<Token> Read(string path)
        {
            once.Clear();
            defines.Clear();
            parameters.Clear();
            var result = new List<Token>();
            defines["NULL"] = new[] { new Token(TokenKind.CONSTANT, 0) };
            Expand(Normalize(path), result, 0);
            return result;
        }

        // 只允许内存中的 .h 被包含，限定深度、累计数量、词法单元数量。
        private void Expand(string path, List<Token> destination, int depth)
        {
            if (once.Contains(path)) return;
            if (depth > 24 || ++includeCount > 512)
                throw new BackendFault("INCLUDE_LIMIT", "Include depth or count limit exceeded.", ErrorSource.Resource);
            if (depth > 0 && !path.EndsWith(".h", StringComparison.OrdinalIgnoreCase))
                throw new BackendFault("INCLUDE", "Only header files can be included.");
            string contents;
            if (Headers.TryGetValue(path, out contents)) once.Add(path);
            else contents = files[path];
            CheckComments(path, contents);
            var tokens = new LexedDocument(new Document(path, contents + "\n"), report).Tokens;
            var conditions = new Stack<bool>();
            bool enabled = true;
            for (int index = 0; index < tokens.Length; index++)
            {
                var tok = tokens[index];
                if (tok.Kind == TokenKind.EOL) continue;
                if (tok.Kind != '#')
                {
                    if (enabled) index = Substitute(tokens, index, destination, 0);
                    continue;
                }
                int start = index + 1;
                while (index < tokens.Length && tokens[index].Kind != TokenKind.EOL) index++;
                if (start >= index) continue;
                string directive = tokens[start].Value as string;
                string operand = start + 1 < index ? tokens[start + 1].Value?.ToString() : "";
                if (directive == "if" || directive == "ifdef" || directive == "ifndef")
                {
                    conditions.Push(enabled);
                    if (directive == "if")
                    {
                        if (operand == "defined" && start + 2 < index)
                        {
                            int id = start + 2;
                            if (tokens[id].Kind == '(') id++;
                            enabled &= id < index && defines.ContainsKey(tokens[id].Value?.ToString() ?? "");
                        }
                        else if (index == start + 2 && (operand == "0" || operand == "1")) enabled &= operand == "1";
                        else throw new BackendFault("IF", "Unsupported #if expression.", ErrorSource.Program, tok.Location);
                    }
                    else enabled &= defines.ContainsKey(operand ?? "") == (directive == "ifdef");
                }
                else if (directive == "else" || directive == "endif")
                {
                    if (conditions.Count == 0)
                        throw new BackendFault("IF", "Unmatched conditional.", ErrorSource.Program, tok.Location);
                    enabled = directive == "endif" ? conditions.Pop() : conditions.Peek() && !enabled;
                }
                else if (enabled)
                {
                    switch (directive)
                    {
                        case "include":
                            if (start + 1 >= index) throw new BackendFault("INCLUDE", "Header name expected.", ErrorSource.Program, tok.Location);
                            bool relative = tokens[start + 1].Kind == TokenKind.STRING_LITERAL;
                            if (!relative)
                            {
                                if (tokens[start + 1].Kind != '<' || tokens[index - 1].Kind != '>')
                                    throw new BackendFault("INCLUDE", "Invalid include.", ErrorSource.Program, tok.Location);
                                operand = string.Concat(tokens.Skip(start + 2).Take(index - start - 3)
                                    .Select(part => part.Kind < 256 ? ((char)part.Kind).ToString() : part.Value?.ToString()));
                            }
                            Expand(Resolve(path, operand ?? "", relative, tok.Location), destination, depth + 1);
                            break;
                        case "define":
                            if (string.IsNullOrEmpty(operand))
                                throw new BackendFault("DEFINE", "Macro name expected.", ErrorSource.Program, tok.Location);
                            int body = start + 2;
                            parameters.Remove(operand);
                            if (body < index && tokens[body].Kind == '(' &&
                                tokens[body - 1].EndLocation.Index == tokens[body].Location.Index)
                            {
                                var names = new List<string>();
                                for (body++; body < index && tokens[body].Kind != ')'; body++)
                                {
                                    if (tokens[body].Kind == ',') continue;
                                    if (tokens[body].Kind != TokenKind.IDENTIFIER || names.Count >= 32 ||
                                        names.Contains((string)tokens[body].Value))
                                        throw new BackendFault("DEFINE", "Invalid macro parameter.", ErrorSource.Program, tok.Location);
                                    names.Add((string)tokens[body].Value);
                                }
                                if (body++ >= index) throw new BackendFault("DEFINE", "Unterminated macro parameters.", ErrorSource.Program, tok.Location);
                                parameters.Add(operand, names.ToArray());
                            }
                            defines[operand] = tokens.Skip(body).Take(index - body).ToArray();
                            break;
                        case "undef": defines.Remove(operand ?? ""); break;
                        case "pragma": if (operand == "once") once.Add(path); break;
                        default: throw new BackendFault("DIRECTIVE", "Unsupported preprocessor directive.", ErrorSource.Program, tok.Location);
                    }
                }
            }
            if (conditions.Count != 0)
                throw new BackendFault("IF", "Unterminated conditional in " + path + ".");
            AddMissingDeclarations(path, destination);
        }

        // 可见头由项目层生成，隐藏头也可以只在编译环境中存在。先展开条件编译，
        // 再检查当前编译单元真实可见的声明，保留手写参数名和位置，冲突由绑定阶段拒绝。
        private void AddMissingDeclarations(string path, List<Token> destination)
        {
            if (!injected.TryGetValue(path, out var declarations)) return;
            var present = new HashSet<string>();
            int braces = 0;
            for (int i = 0; i + 1 < destination.Count; i++)
            {
                Token token = destination[i];
                if (token.Kind == '{') braces++;
                if (token.Kind == '}') braces--;
                if (braces == 0 && token.Kind == TokenKind.IDENTIFIER && destination[i + 1].Kind == '(')
                    present.Add((string)token.Value);
            }
            foreach (var pair in declarations)
            {
                if (present.Contains(pair.Key)) continue;
                var prototype = new LexedDocument(new Document(path, pair.Value), report).Tokens;
                if ((remaining -= prototype.Length) < 0)
                    throw new BackendFault("TOKEN_LIMIT", "Declaration limit exceeded.", ErrorSource.Resource);
                destination.AddRange(prototype.Where(t => t.Kind != TokenKind.EOL));
            }
        }

        // 词法器会忽略到文件末尾仍未闭合的块注释。显式报错，避免误执行截断的程序。
        private static void CheckComments(string path, string source)
        {
            for (int index = 0; index < source.Length; index++)
            {
                char c = source[index];
                if (c == '"' || c == '\'')
                {
                    while (++index < source.Length && source[index] != c)
                        if (source[index] == '\\') index++;
                }
                else if (c == '/' && index + 1 < source.Length)
                {
                    if (source[index + 1] == '/')
                    {
                        index = source.IndexOf('\n', index + 2);
                        if (index < 0) return;
                    }
                    else if (source[index + 1] == '*')
                    {
                        int close = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                        if (close < 0)
                        {
                            var failure = new BackendFault("COMMENT", "Unterminated block comment.");
                            failure.Diagnostic.File = path;
                            failure.Diagnostic.Line = 1;
                            for (int i = 0; i < index; i++) if (source[i] == '\n') failure.Diagnostic.Line++;
                            failure.Diagnostic.Column = index - source.LastIndexOf('\n', index);
                            throw failure;
                        }
                        index = close + 1;
                    }
                }
            }
        }

        // 支持定长形参的宏。展开前后都计数，避免重复参数造成指数级临时分配。
        private int Substitute(IList<Token> tokens, int pos, List<Token> destination, int depth)
        {
            Token token = tokens[pos];
            if (--remaining < 0 || depth > 24)
                throw new BackendFault("TOKEN_LIMIT", "Macro or token limit exceeded.", ErrorSource.Resource, token.Location);
            if (token.Kind == '#') throw new BackendFault("DEFINE", "Invalid macro replacement.", ErrorSource.Program, token.Location);
            if (token.Kind != TokenKind.IDENTIFIER || !defines.TryGetValue((string)token.Value, out var expansion))
            {
                destination.Add(token);
                return pos;
            }
            var arguments = new List<List<Token>>();
            if (parameters.TryGetValue((string)token.Value, out var names))
            {
                if (pos + 1 >= tokens.Count || tokens[pos + 1].Kind != '(')
                {
                    destination.Add(token);
                    return pos;
                }
                var current = new List<Token>();
                int nesting = 0;
                for (pos += 2; pos < tokens.Count; pos++)
                {
                    var part = tokens[pos];
                    if (part.Kind == ')' && nesting == 0)
                    {
                        if (current.Count != 0) arguments.Add(current);
                        break;
                    }
                    if (part.Kind == ',' && nesting == 0)
                    {
                        arguments.Add(current);
                        current = new List<Token>();
                        continue;
                    }
                    if (part.Kind == '(') nesting++;
                    if (part.Kind == ')') nesting--;
                    if (part.Kind != TokenKind.EOL) current.Add(part);
                }
                if (pos >= tokens.Count || arguments.Count != names.Length)
                    throw new BackendFault("DEFINE", "Invalid macro arguments.", ErrorSource.Program, token.Location);
            }
            var replaced = new List<Token>();
            foreach (var part in expansion)
            {
                int parameter = names != null && part.Kind == TokenKind.IDENTIFIER ? Array.IndexOf(names, (string)part.Value) : -1;
                generated -= parameter >= 0 ? arguments[parameter].Count : 1;
                if (generated < 0)
                    throw new BackendFault("TOKEN_LIMIT", "Macro output limit exceeded.", ErrorSource.Resource, token.Location);
                if (parameter >= 0) replaced.AddRange(arguments[parameter]);
                else replaced.Add(new Token(part.Kind, part.Value, token.Location, token.EndLocation));
            }
            for (int i = 0; i < replaced.Count; i++) i = Substitute(replaced, i, destination, depth + 1);
            return pos;
        }
    }
}
