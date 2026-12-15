/*
 * @Author: your name
 * @Description: 真实批次判定与公开调试隔离、异步回执和提交版本选择
 * @Date: 2026-12-15 12:05:40
 */
using System;
using System.Collections.Generic;
using System.Linq;
using Bogu.Ide.CLanguage;
using Bogu.Ide.Core;
using Bogu.Ide.Entry;
using NUnit.Framework;

namespace Bogu.Ide.Tests.Editor
{
    public sealed class SubmissionTests : SessionFixture
    {
        private const string Sentinel = "PRIVATE_CASE_967235";

        // 只对网关回执注入乱序、超时及异常，不代替真实编译与判定。
        private sealed class DelayedGateway : ISubmissionGateway
        {
            public readonly List<Submission> Calls = new List<Submission>();
            public readonly List<Action<Receipt>> Replies = new List<Action<Receipt>>();
            public bool Fault;
            public void Submit(Submission submission, Action<Receipt> complete)
            {
                Calls.Add(submission);
                Replies.Add(complete);
                if (Fault) throw new InvalidOperationException(Sentinel);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void T14_RealValidationOfAnOlderSnapshotCanBeRestoredOrKept(bool restore)
        {
            var project = Template();
            using (var gateway = new ArchiveSubmission(project, new CLanguageBackend(), Store, true))
            {
                OpenSession(project, gateway: gateway);
                Session.Editing = true;
                Set("start", "0");
                Set("end", "count");
                string passing = Session.Text(Main);
                Session.Submit();
                Assert.IsTrue(Session.Submitting);
                Set("start", "1");
                string later = Session.Text(Main);
                Until(() => !Session.Submitting);
                Assert.IsTrue(Session.CanRestorePassed, Session.SubmissionText);
                Assert.AreEqual(later, Session.Text(Main));
                if (restore) Session.RestorePassed();
                else Session.KeepChanges();
                Assert.AreEqual(restore ? passing : later, Session.Text(Main));
                Assert.IsFalse(Session.CanRestorePassed);
                Assert.IsTrue(Session.ResetProject());
                Session.Submit();
                Until(() => !Session.Submitting);
                var passed = Store.Load("pass:" + project.Key);
                Assert.AreEqual(1, passed.Revision);
                Assert.AreEqual(passing, passed.Values["source:" + Main]);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void A04_RealHiddenFailureNeverEntersThePublicRun(bool finishPublicFirst)
        {
            var project = Template();
            using (var gateway = new ArchiveSubmission(project, new CLanguageBackend(), Store, true))
            {
                OpenSession(project, gateway: gateway);
                Session.Editing = true;
                Session.English = true;
                Set("start", "0");
                Set("end", "count");
                // 公开演示都可通过。附加输入只在验证器内部产生私有文本。
                Set("setup", "if (count > " + project.PublicInputs.Max() +
                    ") { printf(\"" + Sentinel + "\"); return 1; }");
                Session.ToggleBreakpoint(Main, 8);
                Session.Run();
                Until(() => Session.IsPaused);
                Assert.AreEqual(0, Session.MarkedCount);
                long runId = Session.RunId;
                var variables = Session.Variables.ToArray();
                string history = Session.ConsoleText;
                Session.Submit();
                if (finishPublicFirst)
                {
                    Session.ToggleBreakpoint(Main, 8);
                    Session.Continue();
                    FinishRun();
                    Assert.IsTrue(Session.Submitting);
                }
                Until(() => !Session.Submitting);
                Assert.AreEqual(runId, Session.RunId);
                StringAssert.Contains("Not passed", Session.SubmissionText);
                Assert.AreEqual(0, Store.Load("pass:" + project.Key).Revision);
                if (!finishPublicFirst)
                {
                    Assert.IsTrue(Session.IsPaused);
                    Assert.AreEqual(8, Session.ExecutionLine);
                    Assert.AreEqual(0, Session.MarkedCount);
                    CollectionAssert.AreEquivalent(variables, Session.Variables.ToArray());
                    Assert.AreEqual(history, Session.ConsoleText);
                    Session.ToggleBreakpoint(Main, 8);
                    Session.Continue();
                    FinishRun();
                }
                CollectionAssert.AreEqual(Enumerable.Range(0, 5), Session.Marks);
                Assert.IsEmpty(Session.Diagnostics);
                StringAssert.DoesNotContain(Sentinel, Session.SubmissionText + Session.Message + Session.Status +
                    Session.ConsoleText + string.Concat(Session.Variables.Values));
            }
        }

        [Test]
        public void T18_TimeoutRetryReusesIdentityAndDuplicateOrStaleRepliesHaveNoEffect()
        {
            var gateway = new DelayedGateway();
            OpenSession(gateway: gateway);
            Session.English = true;
            int closed = 0;
            Session.Closed += () => closed++;
            Session.Submit();
            Session.Submit();
            Assert.AreEqual(1, gateway.Calls.Count);
            Assert.IsFalse(Session.Close(true));
            Assert.IsFalse(Session.ResetProject());
            gateway.Replies[0](new Receipt { Id = "wrong", Passed = true });
            Session.Advance(31);
            Assert.IsTrue(Session.SubmissionTimedOut);
            Session.RetrySubmission();
            Assert.AreEqual(2, gateway.Calls.Count);
            string id = gateway.Calls[0].Id;
            Assert.AreEqual(id, gateway.Calls[1].Id);
            gateway.Replies[1](new Receipt { Id = id, Passed = true, Message = "First result" });
            gateway.Replies[0](new Receipt { Id = id, Passed = false, Message = Sentinel });
            Session.Advance();
            StringAssert.Contains("First result", Session.SubmissionText);
            StringAssert.DoesNotContain(Sentinel, Session.SubmissionText);
            Assert.IsFalse(Session.Submitting);
            Session.Submit();
            Assert.AreNotEqual(id, gateway.Calls[2].Id);
            gateway.Replies[0](new Receipt { Id = id, Passed = true });
            Session.Advance();
            Assert.IsTrue(Session.Submitting);
            gateway.Replies[2](new Receipt { Id = gateway.Calls[2].Id, Passed = false });
            Session.Advance();
            Assert.IsTrue(Session.Close());
            Assert.IsTrue(Session.Close());
            Assert.AreEqual(1, closed);
            Assert.AreEqual(3, gateway.Calls.Count);
        }

        [Test]
        public void T14_GatewayExceptionCannotExposePrivateInputs()
        {
            var gateway = new DelayedGateway { Fault = true };
            OpenSession(gateway: gateway);
            Session.Submit();
            Assert.IsTrue(Session.SubmissionTimedOut);
            StringAssert.DoesNotContain(Sentinel, Session.SubmissionText + Session.ConsoleText + Session.Message);
            gateway.Fault = false;
            Session.RetrySubmission();
            Assert.AreEqual(gateway.Calls[0].Id, gateway.Calls[1].Id);
            gateway.Replies[1](new Receipt { Id = gateway.Calls[0].Id, Passed = false });
            Session.Advance();
            Assert.IsFalse(Session.Submitting);
        }
    }
}
