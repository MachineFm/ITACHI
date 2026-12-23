using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Itachi.Core;
using static Itachi.Control.Kit;

namespace Itachi.Control;

/// <summary>The pages that make a new copy of ITACHI usable: the first steps, the AI it thinks with, and what can run on this PC.</summary>
sealed partial class Window_
{
    static void Web(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    static Button Link(string word, string url) => Do(word, () => { Web(url); return Task.CompletedTask; });
    /// <summary>The written guide that came with this copy.</summary>
    static void Guide(string name) { for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent) { var f = Path.Combine(d.FullName, "docs", name); if (File.Exists(f)) { Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { f }, UseShellExecute = false })?.Dispose(); return; } } Say?.Invoke("Kılavuz kurulum klasöründe bulunamadı. Kaynak kodunun docs klasörüne bakın."); }
    static StackPanel Side(params UIElement[] e) { var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; foreach (var x in e) { if (p.Children.Count > 0 && x is FrameworkElement f) f.Margin = new(20, 0, 0, 0); if (x is FrameworkElement m) m.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(x); } return p; }
    static string Gb(double n) => n >= 1e9 ? $"{n / 1e9:0.0} GB" : $"{n / 1e6:0} MB";

    // ------------------------------------------------------------------ first steps

    async Task Start()
    {
        var ai = await Call("ai"); var ready = ai.Bool("ready") == true; var voice = ai.Str("voice") == "gemini";
        Put(Text("Hoş geldiniz. Üç kısa adımda kullanıma hazır olacağım.", 19, Mist));
        Put(Head("1.  Yapay zekâ seçimi"));
        if (ready) Put(Row("Hazır", ai.Bool("on") == true ? $"Kullandığım yapay zekâ: {ai.GetProperty("providers").EnumerateArray().First(p => p.Str("id") == ai.Str("chosen")).Str("name")}." : "Bu bilgisayarda çalışıyorum.", Do("Değiştir", () => Go("AI"))));
        else Put(Row("En hızlı yol: Ücretsiz Gemini anahtarı", "Google hesabınızla oturum açın, “API anahtarı oluştur” düğmesine basın ve anahtarı kopyalayıp buraya yapıştırın. Aynı anahtar doğal ses sağlar. Ücretsiz planda Google, söylediklerinizi ve yazdıklarınızı ürünlerini geliştirmek için kullanabilir.", Link("Ücretsiz anahtar al", "https://aistudio.google.com/apikey")),
            Row("Anahtarı yapıştırın", "Enter’a basın. Anahtar Windows hesabınız için şifrelenir ve yalnızca Google’a bağlanmak için bilgisayardan gönderilir.", Secret("gemini", async () => { Say?.Invoke("Anahtar kontrol ediliyor."); await Use("gemini"); await Go("Start"); Say?.Invoke("Anahtar çalışıyor. Denemek için Ctrl+Alt+V’ye basıp merhaba deyin."); })),
            Row("Diğer seçenekler", "ChatGPT, Claude, OpenRouter, Groq veya kendi sunucunuz.", Do("Başka bir yapay zekâ seç", () => Go("AI"))), Row("İnternetsiz kullanım", "Güçlü bir NVIDIA ekran kartı ve büyük bir dosya indirmeniz gerekir.", Do("Bu bilgisayarda çalıştır", () => Go("Offline"))));
        if (ready && !voice) Put(Row("Doğal ses", "Gemini anahtarı yoksa konuşmak ve dinlemek için bu bilgisayardaki bileşenleri kullanırım.", Do("Sesi ayarla", () => Go("Voice"))));
        Put(Head("2.  Hakkınızda")); You_(true);
        Put(Head("3.  Beni nasıl çağırabilirsiniz?"), Keys("Ctrl+Alt+V", "Benimle konuşun. Durdurmak için tekrar basın."), Keys("Ctrl+Alt+Space", "Bana yazın. Bu kısayolu başka bir program kullanıyorsa Ctrl+Alt+I’ye basın."), Keys("Ctrl+Alt+H", "Kontrol panelini açın veya kapatın."), Keys("Ctrl+Alt+X", "Her şeyi kapatın ve konuşmayı durdurun."), Keys("Ctrl+Alt+Y veya N", "İzin istediğimde onaylayın veya reddedin."), Keys("Ctrl+Alt+End", "Acil durdurma. Devam etmek için “resume” yazın."));
        Put(Row("Adımla çağır", "Mikrofon bu bilgisayarda açık kalır ve “Itachi” veya “Jarvis” sözcüklerini dinler.", Switch("Call me by name", On("voice.wake"), Keep("voice.wake"))), Row("Windows ile başlat", null, Switch("Start with Windows", Startup.On, v => { Startup.Set(v == "true"); Say?.Invoke("Kaydedildi."); return Task.CompletedTask; })));
        Put(Text("Tüm ayarları daha sonra değiştirebilirsiniz. Buraya dönmek için “settings” yazın.", 15, Mist).Gap(t: 24), Do("Bitir", () => { Close(); return Task.CompletedTask; }, size: 19).Gap(t: 10, b: 30));
    }
    static FrameworkElement Keys(string key, string what) => Row(key, null, Text(what, 15, Mist));

    void You_(bool brief)
    {
        Put(Row("Hitap şekli", "Size nasıl hitap edeyim?", Field("Call you", V("address", "sir"), Keep("address"), 160)), Row("Mesleğiniz", "Örneğin “Küçük bir dükkân işleten fotoğrafçıyım” gibi tek bir cümle yazın. Daha iyi yanıtlar için bu bilgi seçtiğiniz yapay zekâya gönderilir.", Field("What you do", V("about", ""), Keep("about"), 340)), Row("Şehriniz", "Hava durumu için kullanılır.", Field("Your city", V("city", ""), Keep("city"), 200)));
        if (brief) return;
        Put(Row("Biraz mizah", "Günde en fazla bir kez ve asla ciddi konularda değil.", Switch("A little humour", V("humour", "true") == "true", Keep("humour"))), Row("Favori YouTube kanalınız", "“Favori kanalımdaki son videoyu oynat” isteği için kullanılır.", Field("Favourite channel", V("youtube.favorite", ""), Keep("youtube.favorite"), 260)));
        Put(Head("Dosyalarınızın konumu"), Row("Arama yapabileceğim klasörler", "Noktalı virgülle ayırın. Boş bırakırsanız Masaüstü, Belgeler, İndirilenler ve medya klasörleriniz aranır.", Field("Folders I may search", V("files.folders", ""), Keep("files.folders"), 340)), Row("Kayıt klasörleri", "Noktalı virgülle ayırın. Boş bırakırsanız Videolar klasörü kullanılır.", Field("Recording folders", V("recordings.folders", ""), Keep("recordings.folders"), 340)));
    }
    Task You() { You_(false); return Task.CompletedTask; }

    // ------------------------------------------------------------------ the AI

    /// <summary>Checks the key, takes the suggested model if none was chosen, and switches this service on.</summary>
    async Task Use(string id)
    {
        var r = await Call("ai.models", new { id }); if (V("cloud.model." + id, "").Length == 0) { var best = r.Str("suggested") ?? throw new InvalidOperationException("Anahtar geçerli ancak uygun bir model sunulmuyor. Model adını elle girin."); await Call("settings.set", new { key = "cloud.model." + id, value = best }); }
        await Call("settings.set", new { key = "cloud.provider", value = id }); await Call("settings.set", new { key = "mind.cloud", value = "true" });
    }

    async Task Ai()
    {
        var ai = await Call("ai"); var on = ai.Bool("on") == true; var local = ai.Bool("local") == true; var chosen = ai.Str("chosen");
        Put(Row("Etkin yapay zekâ", on && local ? "İkisi de ayarlı. İlki yanıt veremezse diğeri devreye girer." : null, Text(ai.Bool("ready") != true ? "Henüz yok" : on && ai.GetProperty("providers").EnumerateArray().Any(p => p.Str("id") == chosen && p.Bool("ready") == true) && (!local || V("mind.prefer", "local") == "cloud") ? ai.GetProperty("providers").EnumerateArray().First(p => p.Str("id") == chosen).Str("name")! : local ? "Bu bilgisayar" : "Henüz yok", 16, ai.Bool("ready") == true ? Good : Amber)));
        if (local) Put(Row("Önce başvurulacak kaynak", null, Pick("Ask first", [("local", "Bu bilgisayar"), ("cloud", "Çevrimiçi yapay zekâ")], V("mind.prefer", "local"), Keep("mind.prefer"))));
        Put(Row("Çevrimiçi yapay zekâ kullan", "Sorularınız kendi anahtarınızla aşağıdaki hizmete gönderilir.", Switch("Use an online AI", on, async v => { await Keep("mind.cloud")(v); await Go("AI"); })));
        Put(Head("Hizmet"));
        foreach (var p in ai.GetProperty("providers").EnumerateArray())
        {
            var id = p.Str("id")!; var name = p.Str("name")!; var mine = id == chosen; var key = p.Bool("key") == true; var open = _open == id || _open == null && mine;
            Put(Row(name, p.Str("cost"), Side(Text(mine && on && p.Bool("ready") == true ? "Kullanımda" : key ? "Anahtar kayıtlı" : "", 16, mine && on ? Good : Mist), Do(open ? "Kapat" : "Ayarla", async () => { _open = open ? "" : id; await Go("AI"); })), mine ? Ice : null)); if (!open) continue;
            var inside = new StackPanel { Margin = new(28, 0, 0, 14) }; Put(inside); void In(params UIElement[] e) { foreach (var x in e) inside.Children.Add(x); }
            if (id == "custom") In(Row("Adres", "Ollama için: http://localhost:11434/v1   LM Studio için: http://localhost:1234/v1", Field("Address", V("cloud.url", ""), Keep("cloud.url"), 320)));
            In(Row(id == "custom" ? "Anahtar (gerekiyorsa)" : "Anahtar", key ? "Kayıtlı anahtarı değiştirmek için yenisini yapıştırıp Enter’a basın." : "Anahtarı yapıştırıp Enter’a basın. Anahtar Windows hesabınız için şifrelenir ve bir daha gösterilmez.", p.Str("keyPage") is { Length: > 0 } page ? Side(Secret(p.Str("id") == "gemini" ? "gemini" : "ai." + id, async () => { Say?.Invoke("Anahtar kontrol ediliyor."); await Use(id); _open = id; await Go("AI"); Say?.Invoke("Anahtar geçerli. Bu hizmet artık kullanımda."); }), Link("Anahtar al", page)) : Secret("ai." + id, () => Go("AI"))));
            var list = new StackPanel(); In(Row("Model", "Anahtarınızla erişebildiğiniz modellerden birini seçmek için “Modelleri göster” düğmesine basın.", Side(Field("Model", p.Str("model") ?? "", Keep("cloud.model." + id), 260), Do("Modelleri göster", async () => { Say?.Invoke("Liste alınıyor."); var r = await Call("ai.models", new { id }); Say?.Invoke("Anahtar geçerli."); Offer(list, r.GetProperty("models").EnumerateArray().Select(m => (m.ToString(), m.ToString())).ToArray(), p.Str("model"), async v => { await Keep("cloud.model." + id)(v); _open = id; await Go("AI"); Say?.Invoke("Kaydedildi."); }); }))), list);
            var acts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 12, 0, 0) }; if (!mine || !on) acts.Children.Add(Do("Bunu kullan", async () => { Say?.Invoke("Kontrol ediliyor."); await Use(id); _open = id; await Go("AI"); Say?.Invoke($"{name} artık kullanımda."); }).Gap(r: 26));
            acts.Children.Add(Do("Dene", async () => { Say?.Invoke("Modele bir soru soruluyor."); var r = await Call("ai.try", new { id }); Say?.Invoke(r.Bool("tools") == true ? $"{r.Str("model")} {r.Num("ms") / 1000:0.0} saniyede yanıt verdi ve araçlarımı kullanabiliyor." : $"{r.Str("model")} yanıt verdi ancak istenen aracı kullanmadı. Sohbet edebilir ama işlem yapamaz. Başka bir model seçin."); }).Gap(r: 26));
            if (key) acts.Children.Add(Do("Anahtarı kaldır", async () => { await Call("secret.set", new { name = id == "gemini" ? "gemini" : "ai." + id, value = "" }); _open = id; await Go("AI"); Say?.Invoke("Kaldırıldı."); }, Mist)); In(acts);
        }
        Put(Head("Gizlilik ve sınırlar"), Row("Çevrimiçi yapay zekâ özel bilgilerime erişebilsin", "Kapalıyken e-postalarınız, belleğiniz ve önceki sohbetleriniz paylaşılmaz. Yapay zekâ bu konularda yardımcı olamaz. Açıkken yalnızca sorunuz için gereken bilgiler hizmete gönderilir. Bu bilgisayardaki bir sunucu bu bilgilere her zaman erişebilir.", Switch("Let the online AI see private things", On("cloud.private"), Keep("cloud.private"))), Row("Günlük istek sınırı", "Bu sınıra ulaştığımda çevrimiçi yapay zekâya istek göndermeyi bırakırım. Tek bir soru birden fazla istek gerektirebilir.", Field("Most requests in a day", V("cloud.day", "200"), Keep("cloud.day"), 80)));
    }
    string? _open;

    // ------------------------------------------------------------------ what runs on this PC

    async Task Offline()
    {
        var r = await Call("parts"); var gpu = r.TryGetProperty("gpu", out var g) && g.ValueKind == JsonValueKind.Object ? g : default; var gb = gpu.Num("gb") ?? 0;
        Put(Text("Bu isteğe bağlı bileşenler internetsiz çalışmamı ve verilerinizi bu bilgisayarda tutmamı sağlar. Her dosyayı doğrudan yayıncısından indirir ve kullanmadan önce doğrularım.", 15, Mist));
        Put(Row("Ekran kartı", gb == 0 ? "NVIDIA ekran kartı bulunamadı. Yalnızca çevrimdışı seslendirme çalışır. Çevrimiçi bir yapay zekâ kullanın." : null, Text(gb == 0 ? "Yok" : $"{gpu.Str("name")}, {gb:0} GB", 16, Mist)), Row("Klasör", $"{r.Str("folder")}\n{Gb(r.Num("free") ?? 0)} boş alan var. Daha önce indirilen dosyalar taşınmaz.", Do("Değiştir", async () => { var d = new Microsoft.Win32.OpenFolderDialog { Title = "Büyük dosyalar nereye kaydedilsin?" }; if (d.ShowDialog(this) != true) return; await Call("parts.folder", new { folder = d.FolderName }); await Go("Offline"); }))); if (r.Bool("runtime") == false) Put(Row("Microsoft Visual C++ çalışma zamanı", "Çevrimdışı yapay zekâ ve konuşma tanıma için gereken bu ücretsiz bileşen bilgisayarınızda yüklü değil. Seslendirme bu bileşen olmadan da çalışır.", Do("Microsoft’tan indir", () => { Web("https://aka.ms/vs/17/release/vc_redist.x64.exe"); return Task.CompletedTask; }))); Put(Head("Bileşenler"));
        var rows = new Dictionary<string, (StackPanel Right, TextBlock Note)>();
        foreach (var p in r.GetProperty("parts").EnumerateArray()) { var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; var note = Text("", 14.5, Mist); Put(Row(p.Str("name")!, $"{p.Str("what")} {p.Str("needs")}".Trim(), right), note); rows[p.Str("id")!] = (right, note); }
        void Fill(JsonElement now)
        {
            var busy = now.Bool("busy") == true;
            foreach (var p in now.GetProperty("parts").EnumerateArray())
            {
                var id = p.Str("id")!; var (right, note) = rows[id]; var have = p.Bool("installed") == true; var mine = p.Bool("busy") == true; var state = $"{have}{mine}{busy}"; var total = p.Num("total") ?? 0;
                note.Text = mine ? $"{p.Str("doing")}, {Gb(p.Num("got") ?? 0)} / {Gb(total)}" : p.Str("failed") ?? ""; note.Foreground = mine ? Signal : Amber; note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; if ((string?)right.Tag == state) continue; right.Tag = state; right.Children.Clear();
                if (mine) right.Children.Add(Do("Durdur", async () => await Call("parts.stop"), Mist));
                else if (have) { right.Children.Add(Text("Yüklü", 16, Good)); if (!busy) right.Children.Add(Do("Kaldır", async () => { if (_sure != id) { _sure = id; Say?.Invoke("Dosyalarını bu bilgisayardan silmek için tekrar Kaldır’a basın."); return; } _sure = null; Fill(await Call("parts.remove", new { id })); Say?.Invoke("Kaldırıldı."); }, Mist).Gap(20)); }
                else if (!busy) right.Children.Add(Do($"İndir: {Gb(p.Num("left") ?? 0)}", async () => { var need = p.Num("gpuGb") ?? 0; if (gb + .6 < need && _sure != id) { _sure = id; Say?.Invoke($"{need:0} GB belleğe sahip bir ekran kartı gerekiyor. Ancak {(gb == 0 ? "ekran kartı bulunamadı" : $"kartınızda {gb:0} GB bellek var")}. Bu bileşen büyük olasılıkla çalışmayacak. Yine de indirmek için tekrar basın."); return; } _sure = null; await Call("parts.get", new { id }); Fill(await Call("parts")); }));
            }
        }
        Fill(r); var turn = _turn; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) }; t.Tick += async (_, _) => { if (turn != _turn || !IsLoaded) { t.Stop(); return; } try { Fill(await Call("parts")); } catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException) { t.Stop(); } }; t.Start();
        Put(Head("Bilgisayar kaynakları"), Row("Çevrimdışı yapay zekâ kullan", "Kapatırsanız dosyalar silinmez.", Switch("Use the offline AI", V("mind.local", "true") == "true", Keep("mind.local"))), Row("Model boyutu", "Birden fazla model yüklüyse kullanılır.", Pick("Size to use", [("small", "Küçük"), ("medium", "Orta"), ("large", "Büyük")], V("mind.size", "large"), Keep("mind.size"))), Row("Kendi model dosyanız", "Bir .gguf dosyasının tam yolunu girin. Boş bırakırsanız yukarıdaki seçim kullanılır.", Field("A model file of your own", V("mind.path", ""), Keep("mind.path"), 340)));
        Put(Row("Kaynak kullanımı", "Tasarruf modunda ekran kartı hızla serbest bırakılır. Performans modunda model bellekte tutulur. Oyunlar ve kayıtlar her zaman önceliklidir.", Pick("Use of this PC", [("eco", "Tasarruf"), ("balanced", "Dengeli"), ("performance", "Performans")], V("profile", "balanced"), Keep("profile"))), Row("Ekran kartını serbest bırakma süresi", "Kullanılmadan geçen süre (dakika). Boş bırakırsanız yukarıdaki ayar geçerli olur.", Field("Free the graphics card after", V("mind.release", ""), Keep("mind.release"), 60)), Row("Görüntü işlenirken çevrimdışı yapay zekâyı duraklat", null, Switch("Pause the offline AI while rendering", On("yield.render"), Keep("yield.render"))));
    }
    string? _sure;

    Task About()
    {
        Put(Row("ITACHI", "Windows için kişisel asistan. MIT lisansıyla sunulan ücretsiz ve açık kaynaklı bir yazılımdır.", Text(typeof(Window_).Assembly.GetName().Version!.ToString(3), 16, Mist)), Row("Verileriniz", "Bellek, görevler, anahtarlar ve günlükler bu bilgisayarda saklanır.", Do("Klasörü aç", () => { Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { Paths.Data }, UseShellExecute = false })?.Dispose(); return Task.CompletedTask; })), Row("Hesap bağlantıları", "Google, GitHub ve telefonunuz.", Do("Kılavuzu aç", () => { Guide("INTEGRATIONS.md"); return Task.CompletedTask; })), Row("Güvenlik", "Yapabileceğim işlemler ve bilgisayarınızdan gönderilen bilgiler.", Do("Kılavuzu aç", () => { Guide("SECURITY.md"); return Task.CompletedTask; })), Row("Lisanslar", "Projede kullanılan üçüncü taraf bileşenleri.", Do("Listeyi aç", () => { Guide("THIRD_PARTY_LICENSES.md"); return Task.CompletedTask; })));
        Put(Text("Projeye adını hayranlar verdi. Hiçbir anime, film veya oyun yapımcısıyla bağlantısı yoktur ve bu yapımcıların onayını almamıştır.", 15, Mist).Gap(t: 24)); return Task.CompletedTask;
    }
}
