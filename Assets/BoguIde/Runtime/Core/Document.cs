/*
 * @Author: your name
 * @Description: 文档模型，限定区域写入、按文件管理撤销记录及保存基准
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Bogu.Ide.Core
{
    // 编辑意图区分普通按键与整块输入。默认推断适用于键盘单字符。
    public enum EditAction { Auto, Typing, Backspace, Paste, Replace }

    // 只保存片段值数组，未更改的字符串在历史之间共享。
    internal sealed class Document
    {
        // 每文件独立的撤销上限。
        private const int Limit=100;
        private readonly FileSpec spec;
        // 当前内容和保存点独立，撤销可穿过保存点。
        private string[] values, saved;
        private readonly List<string[]> undo=new List<string[]>(), redo=new List<string[]>();
        // 连续输入归并的区域、偏移、种类和时间。
        private int groupPart=-1, next;
        private EditAction group;
        private double last;
        // 两种语言各自的展示缓存。
        private string localText, englishText;
        internal string Path => spec.Path;
        internal bool Dirty => !values.SequenceEqual(saved);
        internal bool ReadOnly => !spec.Parts.Any(p=>p.Kind!=EditKind.ReadOnly);
        internal int UndoCount => undo.Count;

        // 只还原可编辑区域。任何失配交给上层显示。
        internal Document(FileSpec spec,Draft draft,HashSet<string> found)
        {
            this.spec=spec;
            values=Defaults();
            for(int i=0;i<values.Length;i++)
            {
                var p=spec.Parts[i];
                if(p.Kind==EditKind.ReadOnly) continue;
                string key=Key(i);
                if(!draft.Values.TryGetValue(key,out var v)) continue;
                if(!p.Accepts(v)) throw new ArgumentException("Incompatible draft field: "+key);
                values[i]=v;
                found.Add(key);
            }
            saved=values;
        }

        // 文件与区域构成持久化键。
        private string Key(int i)=>spec.Id+"|"+spec.Parts[i].Id;
        private string[] Defaults()=>spec.Parts.Select(p=>p.Text).ToArray();
        private string TextOf(int i,bool en)=>en && spec.Parts[i].Kind==EditKind.ReadOnly ? spec.Parts[i].English : values[i];

        // 未变动时复用展开结果。
        internal string Text(bool en)
        {
            var result=en?englishText:localText;
            if(result!=null) return result;
            var b=new StringBuilder();
            for(int i=0;i<values.Length;i++) b.Append(TextOf(i,en));
            result=b.ToString();
            if(en) englishText=result; else localText=result;
            return result;
        }

        // 展示与配置的最大长度，切语言时仍满足源码限额。
        internal int Size => Math.Max(Text(false).Length,Text(true).Length);

        // 与作者初始模板比较。保存只更新草稿基准，不能消除玩家改过的标记。
        internal IEnumerable<Region> Changes(bool en)
        {
            int pos=0;
            for(int i=0;i<values.Length;i++)
            {
                var p=spec.Parts[i];
                var n=TextOf(i,en).Length;
                if(p.Kind!=EditKind.ReadOnly && values[i]!=p.Text)
                    yield return new Region{Start=pos,Length=n,Id=p.Id,Kind=p.Kind,Options=p.Options.ToArray()};
                pos+=n;
            }
        }

        // 取当前区域，以插入点保留空块。非空选区必须完整包含于单个区域内。
        internal Region At(bool en,int start,int length=0)
        {
            if(start<0 || length<0 || start>Text(en).Length-length) return null;
            int pos=0;
            Region edge=null;
            for(int i=0;i<values.Length;i++)
            {
                var p=spec.Parts[i];
                int n=TextOf(i,en).Length;
                if(p.Kind!=EditKind.ReadOnly && pos<=start && start+length<=pos+n)
                {
                    var match=new Region{Start=pos,Length=n,Kind=p.Kind,Id=p.Id,Options=p.Options.ToArray()};
                    if(start<pos+n || n==0) return match;
                    edge=match;
                }
                pos+=n;
            }
            return edge;
        }

        // 写入先验证合法性，失败时不改变历史、光标约束及文本。
        internal bool Edit(bool en,int start,int length,string add,double time,int available,EditAction action)
        {
            var r=At(en,start,length);
            if (r==null || add==null) return false;
            add=Piece.Normalize(add);
            if(add.Length-length>available) return false;
            int index=Array.FindIndex(spec.Parts,p=>p.Id==r.Id && p.Kind!=EditKind.ReadOnly);
            var part=spec.Parts[index];
            var old=values[index];
            int offset=start-r.Start;
            if(r.Kind==EditKind.Choice && (offset!=0 || length!=old.Length)) return false;
            string candidate=old.Remove(offset,length).Insert(offset,add);
            if(!part.Accepts(candidate)) return false;
            if(old==candidate) return true;
            bool atomic=part.Kind==EditKind.Choice || action==EditAction.Paste || action==EditAction.Replace || add.Contains("\n");
            var op=EditAction.Replace;
            if(!atomic && add.Length==1 && length==0) op=EditAction.Typing;
            if(!atomic && add.Length==0 && length==1) op=EditAction.Backspace;
            // 选区替换、换行和粘贴始终单独撤销。
            bool consecutive=op!=EditAction.Replace && op==group && index==groupPart &&
                time>=last && time-last<1 && (op==EditAction.Backspace?start+length:start)==next;
            var copy=(string[])values.Clone();
            copy[index]=candidate;
            if(!consecutive) Push(undo,values);
            redo.Clear();
            Replace(copy);
            group=op;
            last=time;
            groupPart=index;
            next=start+add.Length;
            return true;
        }

        // 保存、焦点改变和光标移动结束当前合并组。
        internal void BreakGroup() { groupPart=-1; }

        private void Replace(string[] copy)
        {
            values=copy;
            localText=englishText=null;
            BreakGroup();
        }

        // 历史容量按实际操作组计算。
        private static void Push(List<string[]> into,string[] item)
        {
            if(into.Count>=Limit) into.RemoveAt(0);
            into.Add(item);
        }

        // 另一份文件可能已经使用了本文件上次释放的容量。先比较变化量再移动历史。
        private bool Fits(string[] nextValues,int available)
        {
            int growth=0;
            for(int i=0;i<values.Length;i++)growth+=nextValues[i].Length-values[i].Length;
            return growth<=available;
        }

        // 移动一组历史并保留另一个方向的记录。
        internal bool Move(bool forward,int available)
        {
            var from=forward?redo:undo;
            if(from.Count==0 || !Fits(from[from.Count-1],available))return false;
            Push(forward?undo:redo,values);
            Replace(from[from.Count-1]);
            from.RemoveAt(from.Count-1);
            return true;
        }

        // 单区域与单文件恢复均可撤销。
        internal bool Reset(int available,string id=null)
        {
            var copy=(string[])values.Clone();
            for(int i=0;i<values.Length;i++)
                if(spec.Parts[i].Kind!=EditKind.ReadOnly && (id==null || spec.Parts[i].Id==id))
                    copy[i]=spec.Parts[i].Text;
            if(!Fits(copy,available))return false;
            if(!copy.SequenceEqual(values))
            {
                Push(undo,values);
                redo.Clear();
                Replace(copy);
            }
            return true;
        }

        // 将当前不可变数组写至暂存批次。提交成功后才移动保存点。
        internal string[] Stage(Draft draft)
        {
            BreakGroup();
            for(int i=0;i<values.Length;i++)
            {
                if(spec.Parts[i].Kind==EditKind.ReadOnly) continue;
                if(values[i]==spec.Parts[i].Text) draft.Values.Remove(Key(i));
                else draft.Values[Key(i)]=values[i];
            }
            return values;
        }
        internal void Confirm(string[] committed) { saved=committed; }
    }

    // 定位结果保留路径、UTF-16 偏移及可见行列。
    public sealed class Hit
    {
        public string Path, Text;
        public int Offset, Length, Line, Column;
    }
}
