using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop.Web;

namespace DOL.UnitTests
{
    /// <summary>
    /// The request-body reader of the web service (owner 2026-12-03): a JSON body sent by HttpClient.PostAsJsonAsync is chunked and
    /// has no Content-Length, so it must be read rather than mistaken for an empty body.
    /// </summary>
    [TestFixture]
    public class UT_WebBody
    {
        private static HttpRequest Request(string json, long? contentLength)
        {
            var context = new DefaultHttpContext();
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = contentLength;
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return context.Request;
        }

        [Test] public async Task AChunkedJsonBodyIsRead()
        {
            GmAccessRequest? body = await WebBody.ReadAsync<GmAccessRequest>(
                Request("{\"account\":\"probe\",\"enabled\":true}", contentLength: null));
            Assert.That(body, Is.EqualTo(new GmAccessRequest("probe", true)));
        }

        [Test] public async Task AJsonBodyWithALengthIsReadToo()
        {
            const string json = "{\"account\":\"probe\",\"enabled\":false}";
            GmAccessRequest? body = await WebBody.ReadAsync<GmAccessRequest>(
                Request(json, Encoding.UTF8.GetByteCount(json)));
            Assert.That(body, Is.EqualTo(new GmAccessRequest("probe", false)));
        }

        [Test] public async Task AnEmptyBodyIsNull()
        {
            Assert.That(await WebBody.ReadAsync<GmAccessRequest>(Request(string.Empty, 0)), Is.Null);
            Assert.That(await WebBody.ReadAsync<GmAccessRequest>(Request(string.Empty, null)), Is.Null);
        }

        [Test] public async Task InvalidJsonIsNull()
        {
            Assert.That(await WebBody.ReadAsync<GmAccessRequest>(Request("{ not json", null)), Is.Null);
        }
    }
}
