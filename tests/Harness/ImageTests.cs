using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using static CadAssistant.Tests;

namespace CadAssistant
{
    internal sealed class ImageTests : HttpMessageHandler
    {
        private int sent;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri;
            Require(request.Headers.Authorization==null && request.Method==HttpMethod.Get && request.Content==null,"anonymous lookup");
            var r = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
            if (++sent == 1)
            {
                Require(url.Host=="zh.wikipedia.org" && Uri.UnescapeDataString(url.Query).Contains("gsrsearch=办公椅&"),"explicit search term");
                var pages=new[]{
                    "http://upload.wikimedia.org/wikipedia/commons/1.jpg",
                    "https://upload.wikimedia.org.example.invalid/wikipedia/commons/2.jpg",
                    "https://upload.wikimedia.org@127.0.0.1/wikipedia/commons/3.jpg",
                    "https://thumb.wikimedia.org:444/wikipedia/commons/4.jpg",
                    "https://thumb.wikimedia.org/wikipedia/commons/thumb/c/chair.jpg"};
                r.Content=new StringContent(Json.Serialize(new {query=new {pages=Array.ConvertAll(pages,u=>new {title="椅",thumbnail=new {source=u}})}}));
            }
            else
            {
                Require(url.Host=="thumb.wikimedia.org" && url.Port==443 && url.AbsolutePath.EndsWith("/chair.jpg"),"thumbnail allowlist");
                r.Content=new ByteArrayContent(new byte[]{255,216,255});
                r.Content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            }
            return Task.FromResult(r);
        }
        internal static async Task RunAll()
        {
            var handler=new ImageTests();
            var matches=await ReferenceImages.Search("办公椅",CancellationToken.None,handler);
            Require(matches.Length==1 && handler.sent==2 && Json.Serialize(matches).Contains("data:image/jpeg;base64,"),"one permitted image");
            var profile=new Profile{endpoint="https://api.deepseek.com",options=ModelOptions.Defaults("ds-flash")};
            const string png="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=";
            ReferenceImages.Validate(png,profile);
            foreach(var image in new[]{"https://example.invalid","data:image/png;base64,abc",png})
            {
                if(image==png)profile.options=ModelOptions.Defaults("ds-pro");
                try{ReferenceImages.Validate(image,profile);throw new Exception("invalid picture");}
                catch(InvalidOperationException){}
            }
            Console.WriteLine("PASS reference host allowlist, no model credentials, malformed image and text profile rejection");
        }
    }
}
