using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Crypton.App.Mvvm;
using Crypton.App.Services;
using Crypton.Core.Model;
using Crypton.Core.Services;

namespace Crypton.App.ViewModels;

/// <summary>Tek bir silme işlemi (ör. bir klasör ve içindekiler) çöp kutusunda tek satırdır ve birlikte geri getirilir.</summary>
public sealed class TrashRow
{
    public Guid DeletionId { get; init; }
    public string Kind { get; init; } = "";
    public string Name { get; init; } = "";
    public string Contents { get; init; } = "";
    public DateTimeOffset DeletedAt { get; init; }
    public int DaysLeft { get; init; }
    public string DeletedAtText => DeletedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public string DaysLeftText => DaysLeft <= 1 ? "1 günden az" : $"{DaysLeft} gün";
    public string DeletionNo => Trash.ShortId(DeletionId);
    public override string ToString() => Name;
}

public sealed class TrashViewModel : ObservableObject, IDisposable
{
    private readonly AppController _app;
    private readonly LocalVaultService _svc;
    private TrashRow? _selected;
    private string? _status;
    private bool _error;
    private bool _busy;
    private bool _disposed;

    public TrashViewModel(AppController app)
    {
        _app = app;
        _svc = app.Vault ?? throw new InvalidOperationException();
        _svc.Changed += OnChanged;
        Restore = new AsyncCommand(p => RestoreAsync(p as TrashRow ?? Selected), p => !Busy && (p is TrashRow || Selected != null));
        Purge = new AsyncCommand(p => PurgeAsync(p as TrashRow ?? Selected), p => !Busy && (p is TrashRow || Selected != null));
        EmptyTrash = new AsyncCommand(() => PurgeAsync(null), () => !Busy && Rows.Count > 0);
        RefreshCommand = new AsyncCommand(RefreshAsync);
        _ = RefreshAsync();
    }

    public ObservableCollection<TrashRow> Rows { get; } = new();
    public bool IsEmpty => Rows.Count == 0;
    public TrashRow? Selected { get => _selected; set => Set(ref _selected, value); }
    public string? Status { get => _status; set => Set(ref _status, value); }
    public bool StatusIsError { get => _error; set => Set(ref _error, value); }
    public bool Busy { get => _busy; set => Set(ref _busy, value); }
    public ICommand Restore { get; }
    public ICommand Purge { get; }
    public ICommand EmptyTrash { get; }
    public ICommand RefreshCommand { get; }

    private void OnChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(async () => { if (!_disposed) await RefreshAsync(); });

    public async Task RefreshAsync()
    {
        try
        {
            var snap = await _svc.GetSnapshotAsync();
            if (_disposed) return;
            var now = DateTimeOffset.UtcNow;
            var rows = new List<TrashRow>();
            var ids = snap.Folders.Where(f => f.IsDeleted).Select(f => f.DeletionId)
                .Concat(snap.Entries.Where(e => e.IsDeleted).Select(e => e.DeletionId))
                .OfType<Guid>().Distinct();
            foreach (var id in ids)
            {
                var folders = snap.Folders.Where(f => f.DeletionId == id && f.IsDeleted).ToList();
                var entries = snap.Entries.Where(e => e.DeletionId == id && e.IsDeleted).ToList();
                var folderIds = folders.Select(f => f.Id).ToHashSet();
                var top = folders.FirstOrDefault(f => f.ParentId is not Guid p || !folderIds.Contains(p));
                var deletedAt = (DateTimeOffset?)top?.DeletedAt ?? entries.First().DeletedAt!.Value;
                rows.Add(new TrashRow
                {
                    DeletionId = id,
                    Kind = top != null ? "Klasör" : "Kayıt",
                    Name = top?.Name ?? entries.First().Title,
                    Contents = top != null
                        ? $"{folders.Count - 1} alt klasör, {entries.Count} kayıt"
                        : entries.First().Username,
                    DeletedAt = deletedAt,
                    DaysLeft = Trash.DaysLeft(deletedAt, now),
                });
            }
            Rows.Clear();
            foreach (var r in rows.OrderByDescending(r => r.DeletedAt)) Rows.Add(r);
            Raise(nameof(IsEmpty));
        }
        catch (Exception ex)
        {
            Status = ErrorText.ToUserMessage(ex);
            StatusIsError = true;
        }
    }

    private async Task RestoreAsync(TrashRow? row)
    {
        if (row == null) return;
        Busy = true;
        try
        {
            await _svc.RestoreAsync(row.DeletionId);
            Status = $"\"{row.Name}\" geri getirildi." + (row.Kind == "Klasör" ? " İçindeki kayıtlar da geri geldi." : "");
            StatusIsError = false;
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Status = "Geri getirilemedi: " + ErrorText.ToUserMessage(ex);
            StatusIsError = true;
        }
        finally { Busy = false; }
    }

    private async Task PurgeAsync(TrashRow? row)
    {
        var msg = row == null
            ? $"Çöp kutusundaki {Rows.Count} silme işleminin tamamı KALICI olarak silinecek. Bu işlem geri alınamaz (yalnızca daha önce alınmış yedeklerden dönülebilir)."
            : $"\"{row.Name}\" ({row.Contents}) KALICI olarak silinecek. Bu işlem geri alınamaz (yalnızca daha önce alınmış yedeklerden dönülebilir).";
        if (!Dialogs.Confirm("Kalıcı olarak sil", msg, "Kalıcı olarak sil", danger: true, requireCheck: "Bu öğelerin bir daha geri getirilemeyeceğini anlıyorum.")) return;
        Busy = true;
        try
        {
            await _svc.PurgeAsync(row?.DeletionId);
            Status = row == null ? "Çöp kutusu boşaltıldı." : "Kalıcı olarak silindi.";
            StatusIsError = false;
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Status = ErrorText.ToUserMessage(ex);
            StatusIsError = true;
        }
        finally { Busy = false; }
    }

    public void Dispose()
    {
        _disposed = true;
        _svc.Changed -= OnChanged;
        Rows.Clear();
    }
}
