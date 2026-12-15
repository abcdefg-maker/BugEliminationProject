/*
 * @Author: your name
 * @Description: 独立示例宿主的数据和盖章扩展，按真实 C 调用记录档案位置
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using Bogu.Ide.Contracts;

namespace Bogu.Ide.Core
{
    // 示例独立提供模板和外部函数。通用工作区不知道档案的判定规则。
    public static class DemoProject
    {
        // v1 模板与美术基准的行号和档案数量对应。
        public static ProjectSpec Create()
        {
            var p = new ProjectSpec {
                Id="stamp-batch", Version="1", DefaultFile="src/main.c",
                Sources=new[]{"src/main.c","src/stamp.c"}, IncludePaths=new[]{"include"},
                EnableGraphics=true, Events=new[]{"stamp"}, Watches=new[]{"count","i"}, PublicInputs=new[]{5,1,6},
                InitialInput=5, MinInput=1, MaxInput=99
            };
            p.Documents.Add(new FileSpec("src/main.c",
                new Piece("#include \"stamp.h\"\n\nint main(void) {\n    "),
                new Piece("const int count = load_batch();","count",EditKind.Line),
                new Piece("\n"),
                new Piece("","setup",EditKind.Block),
                new Piece("\n    "),
                new Piece("// 依次为每份档案盖章",english:"// Stamp each record once."),
                new Piece("\n    for (int i = "),
                new Piece("1","start",EditKind.Expression),
                new Piece("; i "),
                new Piece("<","comparison",EditKind.Choice,new[]{"<","<=",">",">=","==","!="}),
                new Piece(" "),
                new Piece("count - 1","end",EditKind.Expression),
                new Piece("; "),
                new Piece("++i","step",EditKind.Expression),
                new Piece(") {\n        stamp("),
                new Piece("i","index",EditKind.Expression),
                new Piece(");\n    }\n    return "),
                new Piece("0","exit",EditKind.Expression),
                new Piece(";\n}\n")));
            p.Documents.Add(new FileSpec("src/stamp.c",
                new Piece("#include \"archive.h\"\n\nint load_batch(void) {\n    return "),
                new Piece("archive_count()","source",EditKind.Expression),
                new Piece(";\n}\n")));
            p.Documents.Add(new FileSpec("include/stamp.h",
                new Piece("#ifndef STAMP_H\n#define STAMP_H\n\n"),
                new Piece("// 读取档案数量",english:"// Get the number of records."),
                new Piece("\nint load_batch(void);\n\n"),
                new Piece("// 为指定位置的档案盖章",english:"// Stamp a record at this index."),
                new Piece("\nvoid stamp(int index);\n\n#endif\n")));
            p.Documents.Add(new FileSpec("include/archive.h",new Piece("int archive_count(void);\n")));
            p.Documents.Add(new FileSpec("data/batch.txt",new Piece("5\n")));
            p.Documents.Add(new FileSpec("README.md",new Piece(
                "# 首尾漏印\n\n## 任务目标\n每份档案都要盖章，且只能盖一次。\n\n1. 运行程序，观察哪些档案没有盖章。\n2. 对照循环的起点、终点与档案编号。\n3. 修改循环边界，再次运行并检查结果。\n\n## 接口\n`stamp(i)` 的下标从 0 开始，档案上显示的编号从 1 开始。\n\n[main.c](src/main.c)   [stamp.h](include/stamp.h)\n",
                english:"# Missing stamps\n\n## Objective\nStamp each record exactly once.\n\n1. Run the program and inspect the records.\n2. Compare loop bounds with record numbers.\n3. Edit and run again.\n\n## API\n`stamp(i)` uses a zero-based index. Paper labels start at 1.\n\n[main.c](src/main.c)   [stamp.h](include/stamp.h)\n")));
            p.Extensions.Add(new Archive());
            return p;
        }

        // 每次运行绑定独立的批次模型。仅外部数据决定画面中的实际印记。
        private sealed class Archive : IProjectExtension
        {
            public IEnumerable<FunctionSpec> Bind(RunContext context)
            {
                yield return new FunctionSpec {
                    Header="archive.h", Name="archive_count", Signature="int archive_count(void)",
                    IsEvent=false, Mode=CallMode.Sync, Invoke=ev=>context.Input
                };
                yield return new FunctionSpec {
                    Header="stamp.h", Name="stamp", Signature="void stamp(int index)",
                    Mode=CallMode.Sync, IsEvent=true, Invoke=ev=>{
                        int index=ev.Arguments[0];
                        if(index<0 || index>=context.Input) throw new ArgumentOutOfRangeException("index","Record index outside batch.");
                        if(context.Marks.Count>=8192) throw new InvalidOperationException("Record event limit exceeded.");
                        context.Marks.Add(index);
                        return 0;
                    }
                };
            }
        }
    }
}
