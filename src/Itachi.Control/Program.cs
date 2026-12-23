using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Itachi.Core;
using Itachi.Core.Wire;
using static Itachi.Control.Kit;

namespace Itachi.Control;

static class Program
{
    [STAThread] static void Main(string[] a) { using var one = new Mutex(true, @"Local\ItachiSettings-" + Peer.Name, out var mine); if (!mine) return; var app = new Application(); app.Run(new Window_(a.FirstOrDefault() ?? "AI")); }
}

/// <summary>Everything the owner can inspect or change. It runs only while open and holds nothing itself.</summary>
sealed partial class Window_ : Window
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int n);
    readonly PipeClient _core = new(); readonly StackPanel _page = new() { HorizontalAlignment = HorizontalAlignment.Left }; readonly StackPanel _nav = new(); readonly TextBlock _say = Text("", 15, Mist); readonly ScrollViewer _scroll; string _at = ""; int _turn;
    readonly (string Name, string Label, Func<Task> Draw)[] _pages; Dictionary<string, string> _set = [];

    public Window_(string first)
    {
        Title = "ITACHI ayarları"; Width = 1160; Height = 800; MinWidth = 860; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterScreen; Background = Ground; FontFamily = Anek; UseLayoutRounding = true; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        _pages = [("Start", "Başlangıç", Start), ("You", "Siz", You), ("AI", "Yapay zekâ", Ai), ("Offline", "Çevrimdışı", Offline), ("Voice", "Ses", Voice), ("Connections", "Bağlantılar", Connections), ("Permissions", "İzinler", Permissions), ("Memory", "Bellek", Memory_), ("Day", "Günlük plan", Day), ("Behaviour", "Davranış", Behaviour), ("History", "Geçmiş", History), ("Usage", "Kullanım", Usage), ("About", "Hakkında", About)];
        foreach (var (n, label, _) in _pages) { var b = Do(n, () => Go(n), Faint, 18); ((TextBlock)b.Content).Text = label; b.Margin = new(0, 0, 0, 7); _nav.Children.Add(b); }
        _scroll = new() { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }; _scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), Thin); _scroll.SizeChanged += (_, e) => _page.Width = Math.Min(860, Math.Max(400, e.NewSize.Width - 40));
        var g = new Grid { Margin = new(48, 36, 32, 22) }; g.ColumnDefinitions.Add(new() { Width = new(168) }); g.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); g.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) }); g.RowDefinitions.Add(new() { Height = GridLength.Auto });
        g.Children.Add(_nav); Grid.SetColumn(_scroll, 1); g.Children.Add(_scroll); Grid.SetRow(_say, 1); Grid.SetColumn(_say, 1); _say.Margin = new(0, 12, 0, 0); _say.MinHeight = 24; AutomationProperties.SetLiveSetting(_say, AutomationLiveSetting.Polite); g.Children.Add(_say); Content = g;
        Say = s => Dispatcher.Invoke(() => { _say.Text = s; }); SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; int on = 1, ground = 0x110F0D; DwmSetWindowAttribute(h, 20, ref on, 4); DwmSetWindowAttribute(h, 35, ref ground, 4); DwmSetWindowAttribute(h, 34, ref ground, 4); };
        Loaded += async (_, _) => { try { await _core.Connect(4000); await Go(_pages.Any(p => p.Name == first) ? first : "AI"); } catch (Exception e) when (e is TimeoutException or IOException) { _page.Children.Add(Text("ITACHI çalışmıyor. Önce ITACHI’yi başlatın, ardından bu pencereyi yeniden açın.", 20).Gap(t: 60)); } }; Closed += (_, _) => _core.Dispose();
    }

    async Task Go(string name)
    {
        var n = ++_turn; _at = name; foreach (var b in _nav.Children.OfType<Button>()) ((TextBlock)b.Content).Foreground = AutomationProperties.GetName(b) == name ? Ice : Faint;
        _set = (await Call("settings")).Deserialize<Dictionary<string, string>>() ?? []; if (n != _turn) return; _page.Children.Clear(); _say.Text = ""; _scroll.ScrollToTop(); await _pages.First(p => p.Name == name).Draw();
    }
    Task<JsonElement> Call(string m, object? a = null) => _core.Call(m, a ?? new { }, 600_000);
    Func<string, Task> Keep(string key) => async v => { await Call("settings.set", new { key, value = v }); _set[key] = v; Say?.Invoke("Kaydedildi."); };
    string V(string k, string d) => _set.GetValueOrDefault(k) is { Length: > 0 } v ? v : d; bool On(string k) => V(k, "false") is "true" or "1" or "on";
    void Put(params UIElement[] e) { foreach (var x in e) _page.Children.Add(x); }
    static string When(JsonElement e, string n) => DateTimeOffset.TryParse(e.Str(n), out var t) ? t.LocalDateTime.Date == DateTime.Today ? t.LocalDateTime.ToString("h:mm tt") : t.LocalDateTime.ToString("d MMM, h:mm tt") : "hiçbir zaman";

    async Task Connections()
    {
        var list = await Call("connectors"); var google = list.EnumerateArray().Any(c => c.Str("id") is "gmail" or "calendar" && c.Str("state") is not "setup");
        foreach (var c in list.EnumerateArray())
        {
            var st = c.Str("state"); var (word, ink) = st switch { "connected" => ("Bağlı", Good), "broken" => ("Çalışmıyor", Amber), "waiting" => ("Henüz kontrol edilmedi", Mist), "limited" => ("Sınırlı", Mist), "unsupported" => ("Kullanılamıyor", Faint), _ => ("Bağlı değil", Faint) };
            var does = string.Join("; ", c.GetProperty("abilities").EnumerateArray().Select(a => a.Str("what"))); Put(Row(c.Str("name")!, $"{(does.Length > 0 ? char.ToUpper(does[0]) + does[1..] + ". " : "")}{c.Str("detail")}{(c.Str("synced") != null ? $" Son kontrol: {When(c, "synced")}." : "")}", Text(word, 16, ink)));
        }
        Put(Head("Google"), Text("Google Cloud projenizde masaüstü için bir OAuth istemcisi oluşturup kimliğini ve gizli anahtarını buraya yapıştırın. Bu ücretsiz işlemi yalnızca bir kez yapmanız gerekir. Yaklaşık on dakika sürer. Bilgiler Windows hesabınız için şifrelenir ve bir daha gösterilmez.", 15, Mist), Do("Kılavuzu aç", () => { Guide("INTEGRATIONS.md"); return Task.CompletedTask; }).Gap(t: 6));
        Put(Row("İstemci kimliği", "Kaydetmek için Enter’a basın.", Secret("google.client")), Row("İstemci gizli anahtarı", null, Secret("google.secret")), Row("Gmail’de yanıt taslaklarına izin ver", "Taslak oluşturma izni verir. ITACHI e-posta gönderemez.", Switch("Allow reply drafts in Gmail", On("google.drafts"), Keep("google.drafts"))), Row("Sponsorluk tablosu tut", "ITACHI yalnızca kendi oluşturduğu tabloya erişebilir. Diğer tablolarınızı göremez.", Switch("Keep a sponsorship sheet", On("sheets.sponsorships"), Keep("sheets.sponsorships"))));
        Put(Do("Google’da oturum aç", async () => { Say?.Invoke("Tarayıcınızda oturum açma işlemini tamamlayın."); await Call("google.signin"); await Go("Connections"); }).Gap(t: 14), Do("Oturumu kapat ve izni geri al", async () => { await Call("google.signout"); await Go("Connections"); }, Mist).Gap(t: 4));
        Put(Head("GitHub"), Row("GitHub erişim belirteci", "Yalnızca okuma izni olan, erişimi sınırlandırılmış bir belirteç yeterlidir.", Secret("github")));
        var code = new StackPanel(); Put(Head("Telefon"), Text("Telefon sayfanız kendi ücretsiz Cloudflare hesabınızda çalışır. Hesapta yalnızca şifrelenmiş metin saklanır. Kurulum adımları kılavuzdadır.", 15, Mist), Row("Düğüm adresi", "Yeni anahtarlar ve eşleştirme kodu oluşturmak için adresi girin. Önceki telefon eşleştirmesi geçersiz olur.", Field("Address of your node", V("phone.url", ""), async u => { if (u.Length == 0) { await Call("phone.unpair"); await Go("Connections"); return; } var r = await Call("phone.pair", new { url = u }); ShowPairing(code, r); }, 340)), code);
        Put(Do("Tüm bağlantıları kontrol et", async () => { Say?.Invoke("Kontrol ediliyor."); await Call("connectors.sync"); await Go("Connections"); }).Gap(t: 22));
        Put(Head("Bu bilgisayardaki diğer asistanlar"), Row("ITACHI’yi kullanmalarına izin ver", "Claude Desktop veya Claude Code yalnızca planınızı ve belleğinizi okuyabilir, görev ekleyebilir. Okudukları bilgiler hizmet sağlayıcılarına gönderilir. Kurulum adımları kılavuzdadır.", Switch("Let other assistants use ITACHI", On("mcp"), Keep("mcp"))));
        var chats = await Call("chats"); Put(Head("Önceki konuşmalar"), Text(chats.GetArrayLength() == 0 ? "Henüz konuşma aktarılmadı. ChatGPT, Claude veya Google Takeout’tan dışa aktardığınız dosyayı kullanın." : string.Join("   ", chats.EnumerateArray().Select(c => $"{c.Str("source")}: {c.Num("conversations")}")), 15, Mist), Do("Konuşmaları dosyadan içe aktar", async () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Dışa aktarılan dosyalar|*.zip;*.json" }; if (d.ShowDialog(this) != true) return; var r = await Call("chats.import", new { file = d.FileName }); await Go("Connections"); Say?.Invoke($"{r.Num("added")} eklendi, {r.Num("updated")} güncellendi."); }).Gap(t: 8));
    }
    /// <summary>The code is the key. It is drawn here, on this screen, and kept nowhere else.</summary>
    static void ShowPairing(StackPanel at, JsonElement r)
    {
        using var g = new QRCoder.QRCodeGenerator(); using var d = g.CreateQrCode(r.Str("link")!, QRCoder.QRCodeGenerator.ECCLevel.M); var png = new QRCoder.PngByteQRCode(d).GetGraphic(8); var i = new System.Windows.Media.Imaging.BitmapImage(); i.BeginInit(); i.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; i.StreamSource = new MemoryStream(png); i.EndInit();
        FrameworkElement Copy(string n, string v) => Row(n, v, Do("Kopyala", () => { Clipboard.SetText(v); Say?.Invoke("Kopyalandı."); return Task.CompletedTask; })); at.Children.Clear(); at.Children.Add(Text("Düğümde bu iki değeri ayarlayın, ardından kodu telefonunuzla tarayın. Başkalarının kodun fotoğrafını çekmesine izin vermeyin.", 15, Mist).Gap(t: 12)); at.Children.Add(Copy("PC_HASH", r.Str("pcHash")!)); at.Children.Add(Copy("PHONE_HASH", r.Str("phoneHash")!)); at.Children.Add(new Image { Source = i, Width = 230, Height = 230, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 18, 0, 0) });
    }
    FrameworkElement Secret(string n, Func<Task>? then = null) => Field(n, "", async v => { await Call("secret.set", new { name = n, value = v }); Say?.Invoke("Kaydedildi ve şifrelendi."); if (then != null) await then(); }, 260, true);

    async Task Permissions()
    {
        Put(Row("Onay almadan yapabileceklerim", "Gözlemci yalnızca öneride bulunur. Dengeli, geri alınabilen işlemleri yapar, diğerleri için izin ister. Özerk ayrıca izin verdiğiniz uygulamalarda tıklayabilir ve yazabilir.", Pick("?zerklik", [("observer", "Gözlemci"), ("balanced", "Dengeli"), ("autonomous", "Özerk")], V("autonomy", "balanced"), Keep("autonomy"))));
        var caps = await Call("capabilities"); var grants = (await Call("grants")).EnumerateArray().ToList();
        foreach (var (risk, head, about) in new[] { ("reversible", "Geri alınabilen işlemler", ""), ("consequential", "Dış sistemleri etkileyen işlemler", ""), ("irreversible", "Geri alınamayan işlemler", "Yukarıdaki seçimden bağımsız olarak her zaman onay gerekir.") })
        {
            Put(Head(head)); if (about.Length > 0) Put(Text(about, 15, Mist)); foreach (var c in caps.EnumerateArray().Where(c => c.Str("risk") == risk && c.Bool("ownerOnly") != true))
            {
                var id = c.Str("id")!; var g = grants.FirstOrDefault(x => x.Str("capability") == id && x.Str("scope") == "*"); var now = g.ValueKind == JsonValueKind.Object ? g.Str("mode")! : "ask"; var what = c.Str("what")!; (string, string)[] of = risk == "irreversible" ? [("ask", "Sor"), ("never", "Asla")] : [("ask", "Varsayılan"), ("always", "Her zaman"), ("never", "Asla")];
                Put(Row(char.ToUpper(what[0]) + what[1..], null, Pick(what, of, now, async v => { await Call("grants.set", new { capability = id, mode = v }); Say?.Invoke("Kaydedildi."); })));
            }
        }
        var narrow = grants.Where(g => g.Str("scope") != "*").ToList(); if (narrow.Count > 0) { Put(Head("Tek bir uygulama veya siteye verilen izinler")); foreach (var g in narrow) Put(Row($"{g.Str("capability")}, {g.Str("scope")}", g.Str("mode"), Do("Kaldır", async () => { await Call("grants.set", new { capability = g.Str("capability"), scope = g.Str("scope"), mode = "ask" }); await Go("Permissions"); }, Mist))); }
    }

    async Task Memory_()
    {
        var found = new StackPanel(); async Task Find(string q)
        {
            var r = await Call("memory", new { query = q }); found.Children.Clear(); if (r.GetArrayLength() == 0) found.Children.Add(Text(q.Length == 0 ? "Bellek henüz boş. ITACHI’ye “Şunu hatırla…” deyin." : "Eşleşme bulunamadı.", 17, Mist).Gap(t: 24)); string last = "";
            foreach (var f in r.EnumerateArray())
            {
                if (f.Str("entity") != last) { last = f.Str("entity")!; found.Children.Add(Head(char.ToUpper(last[0]) + last[1..])); } var id = f.Str("id")!; var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(Field(f.Str("key")!, f.Str("value")!, async v => { await Call("memory.correct", new { id, value = v }); await Find(q); }, 340)); row.Children.Add(Do("Unut", async () => { await Call("memory.forget", new { id }); await Find(q); }, Mist).Gap(18));
                found.Children.Add(Row(f.Str("key")!, $"{char.ToUpper(f.Str("certainty")![0])}{f.Str("certainty")![1..]}. {(f.Str("source") is "you told me" or "owner" ? "Siz söylediniz" : "Kaynak: " + f.Str("source"))}, {When(f, "updated")}", row));
            }
        }
        var box = (TextBox)Field("Search memory", "", Find, 420); box.TextAlignment = TextAlignment.Left; box.HorizontalAlignment = HorizontalAlignment.Left; Put(Text("Bellekte arama yapabilir, bilgileri değiştirebilir veya sildirebilirsiniz. Enter’a basın.", 15, Mist), box, found); await Find("");
    }

    async Task Voice()
    {
        var sound = await Call("audio"); var ai = await Call("ai"); var gemini = ai.Str("voice") == "gemini"; (string, string)[] Of(string n) => [("", "Windows varsayılanı"), .. sound.GetProperty(n).EnumerateArray().Select(d => (d.Str("id")!, d.Str("name")!))];
        FrameworkElement Device(string title, string list, string key) { var at = new StackPanel(); var all = Of(list); var now = V(key, ""); return Stack(Row(title, null, Side(Text(all.FirstOrDefault(d => d.Item1 == now) is { Item2: { } w } ? w : "Bağlı değil", 16, Mist), Do("Değiştir", () => { Offer(at, all, now, async v => { await Keep(key)(v); await Go("Voice"); Say?.Invoke("Kaydedildi. Bir sonraki konuşmada kullanılacak."); }); return Task.CompletedTask; }))), at); }
        var s = await Call("status"); if (s.TryGetProperty("voice", out var v) && v.ValueKind == JsonValueKind.Object) Put(Row("Etkin ses hizmeti", v.Str("fallback") ?? "Şu anda kullanılan ses hizmetidir.", Text(v.Str("provider") == "gemini-live" ? "Gemini Live" : "Bu bilgisayar", 16, Good)));
        if (!gemini) Put(Row("Gemini anahtarı", "Doğal ses sağlar. Google’ın belirlediği sınırlar içinde ücretsizdir. Anahtarı yapıştırıp Enter’a basın.", Side(Secret("gemini", () => Go("Voice")), Link("Anahtar al", "https://aistudio.google.com/apikey"))));
        Put(Device("Mikrofon", "microphones", "voice.microphone"), Device("Hoparlörler", "speakers", "voice.speakers"), Row("Kulaklık kullanıyorum", "Böylece konuşarak istediğiniz zaman sözümü kesebilirsiniz.", Switch("I use headphones", On("voice.headphones"), Keep("voice.headphones"))));
        Put(Row("Ses hizmeti", "Gemini doğal ses için anahtar gerektirir. Anahtar veya internet bağlantısı yoksa bu bilgisayardaki çevrimdışı seslendirme ve konuşma tanıma bileşenlerini kullanırım.", Pick("Ses hizmeti", [("gemini", "Önce Gemini"), ("local", "Yalnızca bu bilgisayar")], V("voice.provider", "gemini"), Keep("voice.provider"))), Row("Uyandırma sözcüğü", "Bu bilgisayarda “Itachi” veya “Jarvis” sözcüklerini dinler. Bu seçenek açıkken mikrofon açık kalır. Gürültülü ortamlarda algılama zorlaşır.", Switch("Uyand?rma s?zc???", On("voice.wake"), Keep("voice.wake"))), Row("Yanıtları sesli oku", null, Pick("Yan?tlar? sesli oku", [("false", "Evet"), ("true", "Hayır")], On("voice.silent") ? "true" : "false", Keep("voice.silent"))));
        Put(Row("Bu bilgisayardaki İngilizce ses", "Çevrimdışı seslendirme bileşeni gerekir.", Pick("?ngilizce ses", [("26", "George"), ("27", "Lewis"), ("24", "Daniel"), ("16", "Michael"), ("21", "Emma"), ("3", "Heart")], V("voice.local.en", "26"), Keep("voice.local.en"))), Row("Bu bilgisayardaki Hintçe ses", null, Pick("Hint?e ses", [("33", "Omega"), ("34", "Psi"), ("31", "Alpha"), ("32", "Beta")], V("voice.local.hi", "33"), Keep("voice.local.hi"))), Row("Gemini sesi", "Google’ın hazır seslerinden birinin adı.", Field("Gemini sesi", V("voice.gemini", "Charon"), Keep("voice.gemini"), 160)));
        Put(Row("Bu bilgisayardaki konuşma hızı", "Normal hız 1’dir.", Field("H?z", V("voice.speed", "1"), Keep("voice.speed"), 60)), Row("Konuşmanın bitmesini bekleme süresi", "Konuşmanızın bittiğini belirleyen sessizlik süresi (saniye). Sözünüzü kesiyorsam artırın.", Field("Bekleme", V("voice.pause", "0.55"), Keep("voice.pause"), 60)), Row("Yanıttan sonra dinleme süresi", "Saniye cinsinden.", Field("Dinlemeye devam et", V("voice.followup", "8"), Keep("voice.followup"), 60)), Row("Tanımam gereken sözcükler", "Yanlış duyduğum adları virgülle ayırın.", Field("Tan?mam gereken s?zc?kler", V("voice.words", ""), Keep("voice.words"), 340)), Row("Telaffuzlar", "Sözcük=okunuş biçiminde yazın ve virgülle ayırın.", Field("Telaffuzlar", V("voice.say", ""), Keep("voice.say"), 340)), Head("Ses düzeyleri"), Row("Konuşma", "0 ile 1 arasında", Field("Konu?ma sesi", V("volume.voice", "0.9"), Keep("volume.voice"), 80)), Row("Arayüz", null, Field("Aray?z sesi", V("volume.interface", "0.7"), Keep("volume.interface"), 80)), Row("Açılış", null, Field("A??l?? sesi", V("volume.startup", "0.8"), Keep("volume.startup"), 80)), Row("Tüm sesleri kapat", null, Switch("Mute everything", On("mute"), Keep("mute"))));
    }

    Task Day()
    {
        Put(Row("Ev saati", "Kişisel zamanınızın başlangıcı.", Field("Home from", V("routine.home", "13:00"), Keep("routine.home"), 90)), Row("Mesai başlangıcı", "Günlük özet bu saatte, hatırlatma ise on dakika önce gelir.", Field("Work starts", V("routine.start", "15:00"), Keep("routine.start"), 90)), Row("Mesai bitişi", "Bu saatten sonrasına iş planlanmaz.", Field("Work ends", V("routine.end", "21:00"), Keep("routine.end"), 90)), Row("Video yükleme aralığı", "İki video arasındaki gün sayısı.", Field("Upload every", V("cadence.days", "3"), Keep("cadence.days"), 60)), Row("Fikir üretilecek konular", "Virgülle ayırın.", Field("Topics", V("creator.topics", ""), Keep("creator.topics"), 340)));
        Put(Head("Çalışma disiplini"), Row("Eğlence mesaiye sarkarsa", "Nazik bir kez hatırlatır. Duruma göre seçeneği yalnızca teslim tarihi riske girerse uyarır. Sıkı mod ayrıca listedeki uygulamaları duraklatıp simge durumuna küçültebilir.", Pick("Discipline", [("disabled", "Kapalı"), ("gentle", "Nazik"), ("contextual", "Duruma göre"), ("enforced", "Sıkı")], V("discipline", "gentle"), Keep("discipline"))), Row("Duraklatılabilecek uygulamalar", "Yalnızca sıkı modda kullanılır. Hiçbir uygulama kapatılmaz.", Field("Duraklatabilece?i uygulamalar", V("discipline.apps", ""), Keep("discipline.apps"), 340))); return Task.CompletedTask;
    }

    async Task Behaviour()
    {
        Put(Row("Açılış animasyonu", null, Pick("Start-up sequence", [("full", "Tam"), ("off", "Kapalı")], V("startup.sequence", "full"), Keep("startup.sequence"))), Row("Derin düşünme sırasında göz görünümü", "Sharingan kırmızıdır. ITACHI’nin özgün tasarımı altın rengindedir.", Pick("The eye when I think deeply", [("sharingan", "Sharingan"), ("original", "Özgün")], V("eye", "sharingan"), Keep("eye"))), Row("Hareketi azalt", "Hareket yerine soluk geçişler kullanılır. Windows ayarı da dikkate alınır.", Switch("Less motion", On("motion.reduced"), Keep("motion.reduced"))), Row("Windows ile başlat", null, Switch("Start with Windows", Startup.On, v => { Startup.Set(v == "true"); Say?.Invoke("Kaydedildi."); return Task.CompletedTask; })));
        var list = await Call("workflows"); Put(Head("Özel komutlarınız")); if (list.GetArrayLength() == 0) Put(Text("Henüz komut yok. “Çekim zamanı dediğimde OBS’yi aç, ardından rahatsız etme modunu aç” demeyi deneyin.", 17, Mist).Gap(t: 12));
        foreach (var w in list.EnumerateArray()) { var n = w.Str("name")!; Put(Row(n, string.Join(", ardından ", w.GetProperty("steps").EnumerateArray().Select(x => x.ToString())), Do("Unut", async () => { await Call("workflows.forget", new { name = n }); await Go("Behaviour"); }))); }
    }

    async Task History()
    {
        var s = await Call("status"); Put(Text(s.Bool("historyIntact") == true ? "Tüm işlemler burada listelenir. Kayıt değiştirilmemiş." : "Bu kayıt ITACHI dışında değiştirilmiş.", 15, s.Bool("historyIntact") == true ? Mist : Amber)); var h = await Call("history", new { limit = 80 }); if (h.GetArrayLength() == 0) Put(Text("Henüz işlem yok.", 17, Mist).Gap(t: 24));
        foreach (var e in h.EnumerateArray().GroupBy(e => e.Str("action")).Select(g => g.OrderByDescending(x => x.Num("seq")).First())) { var ph = e.Str("phase")!; Put(Row(e.Str("objective") is { Length: > 0 } o ? o : e.Str("capability")!, $"{When(e, "at")}, isteyen: {(e.Str("origin") switch { "owner" => "siz", "model" => "model", "system" => "ITACHI", var x => x })}", Text(ph == "done-unverified" ? "Doğrulanmadı" : char.ToUpper(ph[0]) + ph[1..], 16, ph is "verified" ? Good : ph is "denied" or "failed" or "stopped" ? Amber : Mist))); }
    }

    async Task Usage()
    {
        Put(Text("Bu ay gönderilen veriler burada listelenir. Ücretleri göremiyorum. Ayrıntılar için hizmetin sayfasına bakın. Günlük sınırı Yapay zekâ bölümünde ayarlayabilirsiniz.", 15, Mist)); var u = await Call("usage"); if (u.GetArrayLength() == 0) Put(Text("Bu ay henüz kullanım yok.", 17, Mist).Gap(t: 24));
        foreach (var x in u.EnumerateArray()) Put(Row(x.Str("provider")!, $"{x.Num("requests"):N0} istek{(x.Num("unitsIn") > 0 ? $", {x.Num("unitsIn"):N0} girdi, {x.Num("unitsOut"):N0} çıktı" : "")}", Text(x.Str("provider") == "local" ? "Bu bilgisayarda" : "Çevrimiçi", 16, Mist)));
        var s = await Call("status"); Put(Head("Anlık durum"), Row("Çekirdeğin kullandığı bellek", null, Text($"{s.Num("memoryMb"):0} MB", 16, Mist)), Row("Yerel model", s.GetProperty("localModel").Str("suspended") is { } w ? $"Duraklatma nedeni: {w}." : null, Text(s.GetProperty("localModel").Bool("running") == true ? "Yüklü" : "Uykuda", 16, Mist)));
    }
}

/// <summary>A shortcut in the owner's own Startup folder: visible in Task Manager, removable by hand.</summary>
static class Startup
{
    static string Link => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "ITACHI.lnk");
    public static bool On => File.Exists(Link);
    public static void Set(bool on)
    {
        if (!on) { File.Delete(Link); return; }
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; var l = sh.CreateShortcut(Link); var look = Path.Combine(AppContext.BaseDirectory, "ItachiSpatial.exe"); if (!File.Exists(look)) look = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "v2", "ItachiSpatial.exe")); var now = File.Exists(look);
        l.TargetPath = now ? look : Path.Combine(AppContext.BaseDirectory, "Itachi.exe"); if (now) l.Arguments = "--quiet-start --rest"; l.WorkingDirectory = Path.GetDirectoryName((string)l.TargetPath); l.Save(); // at sign-in only the small eye appears, never the whole cockpit
    }
}
