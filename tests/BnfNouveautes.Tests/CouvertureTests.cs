// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using BnfNouveautes.Core.Covers;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.Tests;

public class CouvertureTests : IDisposable
{
    private readonly string _dossier = Path.Combine(Path.GetTempPath(), $"bnf-couv-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dossier)) Directory.Delete(_dossier, true);
    }

    /// <summary>Faux serveur : renvoie une réponse selon le début de l'URL et note les appels.</summary>
    private sealed class FauxHttp : HttpMessageHandler
    {
        public readonly Dictionary<string, Func<HttpResponseMessage>> Routes = new();
        public readonly List<string> Appels = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Appels.Add(url);
            var route = Routes.FirstOrDefault(r => url.StartsWith(r.Key, StringComparison.Ordinal));
            return Task.FromResult(route.Value?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static HttpResponseMessage Image(int taille = 2000, byte marque = 1)
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Enumerable.Repeat(marque, taille).ToArray()) };
        r.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        return r;
    }

    private static HttpResponseMessage Json(string json)
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        r.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return r;
    }

    private static readonly Book AvecCouvBnf = new() { Ark = "ark:/12148/cb48857014c", Ean = "9791035334291", ACouverture = true };
    private static readonly Book SansCouvBnf = new() { Ark = "ark:/12148/cb488553648", Ean = "9782305139920" };

    [Fact]
    public async Task Bnf_en_priorite_puis_cache_disque()
    {
        var http = new FauxHttp();
        http.Routes["https://catalogue.bnf.fr/couverture"] = () => Image(marque: 7);
        using var svc = new CouvertureService(_dossier, new HttpClient(http));

        var img = await svc.ObtenirAsync(AvecCouvBnf);
        Assert.Equal(7, img![0]);
        Assert.Single(http.Appels);
        Assert.True(File.Exists(Path.Combine(_dossier, "9791035334291.jpg")));

        var encore = await svc.ObtenirAsync(AvecCouvBnf);
        Assert.Equal(7, encore![0]);
        Assert.Single(http.Appels); // servi par le cache, pas de nouvel appel
    }

    [Fact]
    public async Task Open_Library_si_pas_de_couverture_BnF()
    {
        var http = new FauxHttp();
        http.Routes["https://covers.openlibrary.org/b/isbn/9782305139920-M.jpg"] = () => Image(marque: 3);
        using var svc = new CouvertureService(_dossier, new HttpClient(http));

        var img = await svc.ObtenirAsync(SansCouvBnf);
        Assert.Equal(3, img![0]);
        Assert.DoesNotContain(http.Appels, u => u.Contains("catalogue.bnf.fr"));
    }

    [Fact]
    public async Task Google_Books_en_dernier_recours()
    {
        var http = new FauxHttp();
        http.Routes["https://www.googleapis.com/books/v1/volumes"] = () => Json(
            """{"items":[{"volumeInfo":{"imageLinks":{"smallThumbnail":"http://books.google.com/x?id=1&zoom=5&edge=curl","thumbnail":"http://books.google.com/x?id=1&zoom=1&edge=curl"}}}]}""");
        http.Routes["https://books.google.com/x?id=1&zoom=1"] = () => Image(marque: 9);
        using var svc = new CouvertureService(_dossier, new HttpClient(http));

        var img = await svc.ObtenirAsync(SansCouvBnf);
        Assert.Equal(9, img![0]);
        Assert.Contains("https://books.google.com/x?id=1&zoom=1", http.Appels);
    }

    [Fact]
    public async Task Aucune_source_memorise_l_absence()
    {
        var http = new FauxHttp();
        using var svc = new CouvertureService(_dossier, new HttpClient(http));

        Assert.Null(await svc.ObtenirAsync(SansCouvBnf));
        var appels = http.Appels.Count;
        Assert.True(File.Exists(Path.Combine(_dossier, "9782305139920.absent")));

        Assert.Null(await svc.ObtenirAsync(SansCouvBnf));
        Assert.Equal(appels, http.Appels.Count); // pas de nouvel essai avant 7 jours
    }

    [Fact]
    public async Task Ignore_les_images_minuscules_et_les_reponses_non_image()
    {
        var http = new FauxHttp();
        http.Routes["https://covers.openlibrary.org"] = () => Image(taille: 43);
        http.Routes["https://www.googleapis.com"] = () => Json("{}");
        using var svc = new CouvertureService(_dossier, new HttpClient(http));
        Assert.Null(await svc.ObtenirAsync(SansCouvBnf));
    }

    [Fact]
    public async Task Redimensionne_avant_mise_en_cache()
    {
        var http = new FauxHttp();
        http.Routes["https://catalogue.bnf.fr/couverture"] = () => Image();
        using var svc = new CouvertureService(_dossier, new HttpClient(http), _ => new byte[] { 42 });
        var img = await svc.ObtenirAsync(AvecCouvBnf);
        Assert.Equal(new byte[] { 42 }, img);
        Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(Path.Combine(_dossier, "9791035334291.jpg")));
    }

    [Fact]
    public void Cle_de_cache_EAN_sinon_ARK()
    {
        Assert.Equal("9791035334291", CouvertureService.Cle(AvecCouvBnf));
        Assert.Equal("9791035334291", CouvertureService.Cle(new Book { Isbn = "979-10-353-3429-1" }));
        Assert.Equal("ark__12148_cb1", CouvertureService.Cle(new Book { Ark = "ark:/12148/cb1" }));
    }
}
