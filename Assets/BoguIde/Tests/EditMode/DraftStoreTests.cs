/*
 * @Author: your name
 * @Description: 隔离目录测试真实草稿存储的原子提交、冲突与备份恢复
 * @Date: 2026-12-15 11:59:45
 */
using System;
using System.IO;
using System.Linq;
using Bogu.Ide.Core;
using Bogu.Ide.CLanguage;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class DraftStoreTests
    {
        private const string Key = "fixture@v1";
        private string folder;
        private FileDraftStore disk;

        // 每次只创建和清理本用例的目录，绝不读取玩家存档。
        [SetUp]
        public void CreateStore()
        {
            folder = Path.GetFullPath(Path.Combine(".harness", "tmp", "qa", "draft-" + Guid.NewGuid().ToString("N")));
            disk = new FileDraftStore(folder);
        }

        [TearDown]
        public void CleanSandbox()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private static Draft Revision(long version, string text)
        {
            var draft = new Draft { Revision = version };
            draft.Values.Add("src/test.c|loop", text);
            draft.Values.Add("src/other.c|body", "中文注释\n\t<code>");
            return draft;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void A03_StaleWritesNeverReplaceACompleteNewerDraft(bool file)
        {
            IDraftStore store = file ? (IDraftStore)disk : new MemoryDraftStore();
            var first = Revision(1, "a");
            store.Commit(Key, 0, first);
            first.Values.Clear();
            var snapshot = store.Load(Key);
            Assert.AreEqual(2, snapshot.Values.Count);
            snapshot.Values.Clear();
            Assert.AreEqual(2, store.Load(Key).Values.Count);
            store.Commit(Key, 1, Revision(2, "b"));
            Assert.Throws<IOException>(() => store.Commit(Key, 1, Revision(2, "late")));
            Assert.Throws<IOException>(() => store.Commit(Key, 2, Revision(4, "skip")));
            var saved = store.Load(Key);
            Assert.AreEqual(2, saved.Revision);
            CollectionAssert.AreEquivalent(Revision(2, "b").Values, saved.Values);
            Assert.AreEqual(0, store.Load("fixture@v2").Revision);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void A03_RecoveryValidatesTheBackupTemplateBeforeReplacingAnyFile(bool mismatch)
        {
            var project = DemoProject.Create();
            var first = new Draft { Revision = 1 };
            first.Values["src/main.c|" + (mismatch ? "removed" : "start")] = "0";
            disk.Commit(project.Key, 0, first);
            disk.Commit(project.Key, 1, new Draft { Revision = 2 });
            string path = Directory.GetFiles(folder, "*.draft").Single();
            var invalid = new byte[] { 4, 2, 8 };
            File.WriteAllBytes(path, invalid);
            using (var session = new IdeSession(project, new CLanguageBackend(), disk, offerRecovery: true))
            {
                Assert.IsTrue(session.IsClosed && session.LoadFailed && session.CanRecoverDraft);
                session.RecoverDraft();
                if (mismatch)
                {
                    Assert.IsTrue(session.IsClosed && session.LoadFailed && session.CanRecoverDraft);
                    CollectionAssert.AreEqual(invalid, File.ReadAllBytes(path));
                    Assert.IsTrue(File.Exists(path + ".bak"));
                    Assert.IsEmpty(Directory.GetFiles(folder, "*.damaged.*"));
                }
                else
                {
                    Assert.IsFalse(session.IsClosed || session.LoadFailed || session.CanRecoverDraft);
                    Assert.IsFalse(session.HasChanges);
                    StringAssert.Contains("int i = 0;", session.Text("src/main.c"));
                    CollectionAssert.AreEqual(invalid, File.ReadAllBytes(Directory.GetFiles(folder, "*.damaged.*").Single()));
                }
            }
        }

        [Test]
        public void A03_RecoveryCannotRestoreOverANewerValidFile()
        {
            var project = DemoProject.Create();
            disk.Commit(project.Key, 0, new Draft { Revision = 1 });
            var newer = new Draft { Revision = 2 };
            newer.Values["src/main.c|start"] = "0";
            disk.Commit(project.Key, 1, newer);
            string path = Directory.GetFiles(folder, "*.draft").Single();
            byte[] valid = File.ReadAllBytes(path);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            using (var session = new IdeSession(project, new CLanguageBackend(), disk, offerRecovery: true))
            {
                Assert.IsTrue(session.CanRecoverDraft);
                File.WriteAllBytes(path, valid);
                session.RecoverDraft();
                Assert.IsFalse(session.IsClosed || session.LoadFailed);
                StringAssert.Contains("int i = 0;", session.Text("src/main.c"));
                CollectionAssert.AreEqual(valid, File.ReadAllBytes(path));
                Assert.AreEqual(2, disk.Load(project.Key).Revision);
            }
        }

        [Test]
        public void A03_InterruptedCommitAndCorruptionRequireExplicitRecovery()
        {
            disk.Commit(Key, 0, Revision(1, "a"));
            disk.Commit(Key, 1, Revision(2, "b"));
            string file = Directory.GetFiles(folder, "*.draft").Single();
            File.WriteAllBytes(file + ".pending", new byte[] { 1, 2, 3 });
            Assert.AreEqual(2, new FileDraftStore(folder).Load(Key).Revision);
            disk.Commit(Key, 2, Revision(3, "c"));
            byte[] broken = File.ReadAllBytes(file);
            broken[broken.Length - 1] ^= 0x10;
            File.WriteAllBytes(file, broken);
            Assert.Throws<InvalidDataException>(() => disk.Load(Key));
            Assert.Throws<InvalidDataException>(() => disk.Commit(Key, 3, Revision(4, "d")));
            CollectionAssert.AreEqual(broken, File.ReadAllBytes(file));
            disk.Recover(Key);
            var recovered = disk.Load(Key);
            Assert.AreEqual(2, recovered.Revision);
            Assert.AreEqual("b", recovered.Values["src/test.c|loop"]);
            var damaged = Directory.GetFiles(folder, "*.damaged.*").Single();
            CollectionAssert.AreEqual(broken, File.ReadAllBytes(damaged));
            disk.Commit(Key, 2, Revision(3, "retried"));
            Assert.AreEqual("retried", disk.Load(Key).Values["src/test.c|loop"]);
        }
    }
}
