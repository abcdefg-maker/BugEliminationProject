/*
 * @Author: your name
 * @Description: 文本检索、符号声明与引用的只读索引
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Bogu.Ide.Core
{
    public sealed partial class IdeSession
    {
        // 索引仅供导航，编辑过程中不产生编译诊断。
        private static readonly Regex NonCode=new Regex(@"//[^\n]*|/\*[\s\S]*?\*/|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        private static readonly Regex Declaration=new Regex(
            @"(?m)^[ \t]*(?:(?:static|extern|const|unsigned|signed|inline|volatile|typedef)[ \t]+)*(?:struct\s+\w+|enum\s+\w+|[a-zA-Z_]\w*)[ \t*]+(?<name>[a-zA-Z_]\w*)\s*(?<tail>\([^;{}]*\)\s*[\{;]|\[|;|=|\{)",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));

        // 查找按虚拟文件排序，保留位置与该行可读原文。
        public List<Hit> Search(string query,string path=null,bool matchCase=false,bool wholeWord=false)
        {
            var result=new List<Hit>();
            if(IsClosed || string.IsNullOrEmpty(query))return result;
            foreach(var f in Files)
            {
                if(path!=null && f!=path)continue;
                var source=Text(f);
                var comparison=matchCase?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase;
                int i=0,line=1,begin=0,last=0,selectedLine=0;
                string excerpt="";
                while(i<=source.Length-query.Length && (i=source.IndexOf(query,i,comparison))>=0)
                {
                    int next=i+query.Length;
                    if(!wholeWord || ((i==0 || !Word(source[i-1])) && (next==source.Length || !Word(source[next]))))
                    {
                        for(;last<i;last++)if(source[last]=='\n'){line++;begin=last+1;}
                        // 同一行的多个命中共享一份文本，限制单行密集命中的内存成本。
                        if(selectedLine!=line)
                        {
                            int end=source.IndexOf('\n',i);
                            excerpt=source.Substring(begin,(end<0?source.Length:end)-begin);
                            selectedLine=line;
                        }
                        result.Add(new Hit{Path=f,Offset=i,Length=query.Length,Line=line,Column=i-begin+1,
                            Text=excerpt});
                        if(result.Count>=4096){Notice(L("仅列出前 4096 项","First 4096 matches shown."));return result;}
                    }
                    i=next;
                }
            }
            return result;
        }
        private static bool Word(char c)=>char.IsLetterOrDigit(c) || c=='_';
        private static bool IsCode(string path)=>path.EndsWith(".c",StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".h",StringComparison.OrdinalIgnoreCase);

        // 保留行列，屏蔽注释及字符串。无法识别时不给出推断的目的地。
        private string Clean(string path)=>NonCode.Replace(Text(path),m=>Regex.Replace(m.Value,@"[^\n]"," "));
        public List<Hit> References(string symbol)
        {
            var hits=new List<Hit>();
            if(string.IsNullOrEmpty(symbol) || !symbol.All(Word))return hits;
            try
            {
                foreach(string file in Files.Where(IsCode))
                {
                    string code=Clean(file);
                    hits.AddRange(Search(symbol,file,true,true).Where(h=>code[h.Offset]==symbol[0]));
                }
            }
            catch(RegexMatchTimeoutException){hits.Clear();}
            return hits;
        }

        // 只接受作用域外唯一的定义，其次接受唯一声明。
        public Hit Definition(string symbol)
        {
            if(string.IsNullOrEmpty(symbol) || !symbol.All(Word))return null;
            var definitions=new List<Hit>();
            var prototypes=new List<Hit>();
            try
            {
                foreach(var file in Files.Where(IsCode))
                {
                    string code=Clean(file);
                    int depth=0,pos=0;
                    foreach(Match m in Declaration.Matches(code))
                    {
                        var name=m.Groups["name"];
                        if(name.Value!=symbol)continue;
                        for(;pos<m.Index;pos++)depth+=code[pos]=='{'?1:code[pos]=='}'?-1:0;
                        if(depth!=0)continue;
                        var hit=Search(symbol,file,true,true).FirstOrDefault(h=>h.Offset==name.Index);
                        if(hit==null)continue;
                        string tail=m.Groups["tail"].Value;
                        if(tail.StartsWith("(") && tail.EndsWith(";"))prototypes.Add(hit);
                        else definitions.Add(hit);
                    }
                }
            }
            catch(RegexMatchTimeoutException){return null;}
            if(definitions.Count!=0)return definitions.Count==1?definitions[0]:null;
            return prototypes.Count==1?prototypes[0]:null;
        }

        // 仅同版本暂停现场允许在草稿显示变量值。
        public string Hover(string symbol)
        {
            if(string.IsNullOrEmpty(symbol))return "";
            if(IsPaused && !SnapshotChanged && Variables.TryGetValue(symbol,out var value))return symbol+" = "+value;
            return Definition(symbol)?.Text.Trim()??"";
        }
    }
}
