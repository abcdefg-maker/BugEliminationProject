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
    // 存储值只包含稳定区域的有效文字。空草稿的修订从零开始。
    public sealed class Draft
    {
        public long Revision;
        public Dictionary<string,string> Values = new Dictionary<string,string>();

        // 保存请求和成功基准分别持有快照。
        public Draft Copy() => new Draft { Revision=Revision, Values=new Dictionary<string,string>(Values) };
    }

    // 恢复时在同一把写锁内校验备份是否仍适配当前模板。
    public interface IBackupDraftStore
    {
        bool HasBackup(string key);
        void RecoverChecked(string key,Action<Draft> validate);
    }

    // 读写失败向工作区抛出异常，由工作区保留未保存标记。
    public interface IDraftStore
    {
        Draft Load(string key);
        void Commit(string key,long expectedRevision,Draft value);
    }

}
