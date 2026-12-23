using Itachi.Core.Security;
namespace Itachi.Core.Store;
public sealed record Promise(string Id, string Text, string Owner, DateTimeOffset? DueAt, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public sealed class Promises(Db db, IClock clock)
{
    public Promise Save(string text, string owner = "owner", DateTimeOffset? dueAt = null)
    {
        text = SensitiveRedactor.Redact(text?.Trim()); owner = SensitiveRedactor.Redact(string.IsNullOrWhiteSpace(owner) ? "owner" : owner.Trim());
        if (text.Length == 0) throw new ArgumentException("Söz boş olamaz.", nameof(text));
        var now = clock.Now; var id = Guid.NewGuid().ToString("N");
        db.Exec("INSERT INTO promises(id,text,owner,due_at,status,created_at,updated_at) VALUES($id,$text,$owner,$due,'open',$now,$now)", new { id, text, owner, due = dueAt, now }); return Get(id)!;
    }
    public IReadOnlyList<Promise> List(string? status = null, int limit = 50)
    { limit = Math.Clamp(limit, 1, 200); var sql = string.IsNullOrWhiteSpace(status) ? "SELECT * FROM promises ORDER BY CASE status WHEN 'open' THEN 0 ELSE 1 END, due_at, created_at DESC LIMIT $limit" : "SELECT * FROM promises WHERE status=$status ORDER BY due_at, created_at DESC LIMIT $limit"; return db.Query(sql, new { status, limit }, Map); }
    public Promise? Get(string id) => db.Query("SELECT * FROM promises WHERE id=$id", new { id }, Map).SingleOrDefault();
    public bool Done(string id) => Update(id, "done");
    public bool Drop(string id) => Update(id, "dropped");
    bool Update(string id, string status) => db.Exec("UPDATE promises SET status=$status,updated_at=$now WHERE id=$id", new { id, status, now = clock.Now }) > 0;
    static Promise Map(Row r) => new(r.Str("id"), r.Str("text"), r.Str("owner"), r.TimeN("due_at"), r.Str("status"), r.Time("created_at"), r.Time("updated_at"));
}
