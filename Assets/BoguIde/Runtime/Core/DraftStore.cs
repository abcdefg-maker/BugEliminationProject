/*
 * @Author: your name
 * @Description: 草稿存储的乐观并发、校验与原子替换
 * @Date: 2026-12-15 11:59:00
 */
using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace Bogu.Ide.Core
{
    // 内存草稿库供独立宿主和测试使用，生命周期长于窗口。
    public sealed class MemoryDraftStore : IDraftStore
    {
        private readonly Dictionary<string,Draft> entries = new Dictionary<string,Draft>();

        // 读取时不暴露持久对象。
        public Draft Load(string key)
        {
            lock(entries) return entries.TryGetValue(key,out var d) ? d.Copy() : new Draft();
        }

        // 原子比较基准并交换。
        public void Commit(string key,long expectedRevision,Draft value)
        {
            lock(entries)
            {
                if (Load(key).Revision!=expectedRevision || value.Revision!=expectedRevision+1)
                    throw new IOException("Conflicting draft revision.");
                entries[key]=value.Copy();
            }
        }
    }

    // 独立文件目录由宿主指定。路径只采用哈希值，草稿不参与游戏场景状态。
    public sealed class FileDraftStore : IDraftStore, IBackupDraftStore
    {
        private readonly string root;
        // 校验文件上限，限制畸形存档占用。
        private const int Limit=8*1024*1024;
        private const int Format=1;
        public FileDraftStore(string root) { this.root=Path.GetFullPath(root); }

        // 文件名由项目版本和命名空间确定。
        private string FileName(string key)
        {
            using (var hash=SHA256.Create())
                return Path.Combine(root,BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","")+".draft");
        }

        // 主副本损坏时明确报错，恢复入口单独提供。
        public Draft Load(string key)
        {
            var name=FileName(key);
            if (File.Exists(name)) return Read(name,key);
            if (File.Exists(name+".bak")) throw new IOException("Draft missing. Backup available.");
            return new Draft();
        }

        // 显式恢复经校验的备份，保留损坏副本以便排查。
        public bool HasBackup(string key)=>File.Exists(FileName(key)+".bak");
        public void Recover(string key)=>RecoverChecked(key,null);
        public void RecoverChecked(string key,Action<Draft> validate)
        {
            var name=FileName(key);
            using(new FileStream(name+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
            {
                var backup=Read(name+".bak",key);
                if(validate!=null)
                {
                    validate(backup);
                    if(File.Exists(name))
                    {
                        // 另一个窗口可能已经完成抢救，绝不覆盖新的有效主档。
                        bool valid=true;
                        try { validate(Read(name,key)); }
                        catch(InvalidDataException) { valid=false; }
                        catch(EndOfStreamException) { valid=false; }
                        catch(ArgumentException) { valid=false; }
                        catch(InvalidOperationException) { valid=false; }
                        if(valid)return;
                    }
                }
                if (File.Exists(name)) File.Replace(name+".bak",name,name+".damaged."+Guid.NewGuid().ToString("N"));
                else File.Move(name+".bak",name);
            }
        }

        // 同卷临时文件写入并回读，校验通过才移动保存基准。
        public void Commit(string key,long expectedRevision,Draft value)
        {
            Directory.CreateDirectory(root);
            string name=FileName(key), tmp=name+".pending";
            using(new FileStream(name+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
            {
                if (Load(key).Revision!=expectedRevision || value.Revision!=expectedRevision+1)
                    throw new IOException("Conflicting draft revision.");
                byte[] bytes;
                using (var stream=new MemoryStream())
                using (var writer=new BinaryWriter(stream,Encoding.UTF8))
                {
                    writer.Write(Format);
                    writer.Write(key);
                    writer.Write(value.Revision);
                    writer.Write(value.Values.Count);
                    foreach (var entry in value.Values.OrderBy(x=>x.Key,StringComparer.Ordinal))
                    {
                        writer.Write(entry.Key);
                        writer.Write(entry.Value);
                    }
                    writer.Flush();
                    bytes=stream.ToArray();
                }
                if (bytes.Length+32>Limit) throw new IOException("Draft exceeds storage limit.");
                using(var stream=new FileStream(tmp,FileMode.Create,FileAccess.Write,FileShare.None))
                using(var hash=SHA256.Create())
                {
                    stream.Write(hash.ComputeHash(bytes),0,32);
                    stream.Write(bytes,0,bytes.Length);
                    stream.Flush(true);
                }
                Read(tmp,key);
                if(File.Exists(name)) File.Replace(tmp,name,name+".bak");
                else File.Move(tmp,name);
            }
        }

        // 验证校验值、档位、格式和边界后才向内存交付。
        private static Draft Read(string path,string key)
        {
            if(new FileInfo(path).Length>Limit) throw new InvalidDataException("Invalid draft size.");
            var data=File.ReadAllBytes(path);
            using(var hash=SHA256.Create())
            {
                if(data.Length<32 || !hash.ComputeHash(data,32,data.Length-32).SequenceEqual(data.Take(32)))
                    throw new InvalidDataException("Draft checksum failed.");
            }
            using(var reader=new BinaryReader(new MemoryStream(data,32,data.Length-32,false),Encoding.UTF8))
            {
                if(reader.ReadInt32()!=Format || reader.ReadString()!=key) throw new InvalidDataException("Draft identity mismatch.");
                var draft=new Draft { Revision=reader.ReadInt64() };
                int n=reader.ReadInt32();
                if(n<0 || n>100000 || draft.Revision<1) throw new InvalidDataException("Invalid draft fields.");
                for (int i=0;i<n;i++) draft.Values.Add(reader.ReadString(),reader.ReadString());
                if(reader.BaseStream.Position!=reader.BaseStream.Length) throw new InvalidDataException("Trailing draft data.");
                return draft;
            }
        }
    }
}
