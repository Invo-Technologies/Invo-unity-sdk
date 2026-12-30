using System.Text;
using InvoSDK.UI;
using NUnit.Framework;

namespace InvoSDK.Tests
{
    /// <summary>EditMode tests for what the store sends to your checkout endpoint, and for reading a 409 on a purchase.</summary>
    public class InvoCheckoutTests
    {
        [TearDown]
        public void TearDown() => APIManager.GameServerRequestDecorator = null;

        [Test]
        public void CheckoutRequest_CarriesThePlayerSession()
        {
            APIManager.GameServerRequestDecorator = r => r.SetRequestHeader("Authorization", "Bearer my-session");
            using var req = InvoSDKFeaturedPanel.BuildCheckoutRequest(
                "https://api.example.com/checkout", Encoding.UTF8.GetBytes("{}"), 30);
            Assert.AreEqual("Bearer my-session", req.GetRequestHeader("Authorization"));
            Assert.IsNull(req.GetRequestHeader("X-Game-Secret-Key"));
        }

        [Test]
        public void CheckoutRequest_WorksWithoutADecorator()
        {
            using var req = InvoSDKFeaturedPanel.BuildCheckoutRequest(
                "https://api.example.com/checkout", Encoding.UTF8.GetBytes("{}"), 30);
            Assert.AreEqual("POST", req.method);
            Assert.AreEqual(30, req.timeout);
        }

        [TestCase(409, "DUPLICATE_REQUEST", true)]
        [TestCase(409, null, true)]
        [TestCase(409, "IDEMPOTENCY_IN_PROGRESS", false)]
        [TestCase(409, "PHONE_SHARE_APPROVAL_REQUIRED", false)]
        [TestCase(400, "DUPLICATE_REQUEST", false)]
        [TestCase(0, null, false)]
        public void Purchase409_OnlyADuplicateIsDone(long status, string code, bool done)
        {
            var ex = new InvoApiException("x", status, code, null, null, null);
            Assert.AreEqual(done, ItemPurchaseConfirmPanel.AlreadyWentThrough(ex));
        }
    }
}
