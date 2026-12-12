using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Crypton.App.Mvvm;
using Crypton.App.Services;
using Crypton.Core.Model;
using Crypton.Core.Services;
using Crypton.Core.Tools;

namespace Crypton.App.ViewModels;

public enum FolderKind { All, Favorites, Folder }

public sealed class FolderNode : ObservableObject
{
    private readonly VaultViewModel _owner;
    private bool _expanded = true;
    private bool _selected;
    private Visibility _visibility = Visibility.Visible;

    public FolderNode(VaultViewModel owner, FolderKind kind, Guid? id, string name)
    {
        _owner = owner;
        Kind = kind;
        Id = id;
        Name = name;
    }

    public FolderKind Kind { get; }
    public Guid? Id { get; }
    public string Name { get; }
    public int Count { get; set; }
    public string Display => Name;
    public string CountText => Count > 0 ? Count.ToString() : "";
    /// <summary>Segoe MDL2 simge karakteri.</summary>
    public string Glyph => Kind switch
    {
        FolderKind.All => "\uE8F1",
        FolderKind.Favorites => "\uE734",
        _ => "\uE8B7",
    };
    public ObservableCollection<FolderNode> Children { get; } = new();
    public bool IsExpanded { get => _expanded; set => Set(ref _expanded, value); }
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value) && value) _owner.OnFolderSelected(this);
        }
    }
    public Visibility Visibility { get => _visibility; set => Set(ref _visibility, value); }
    public override string ToString() => Name;

    private bool _isDropTarget;
    /// <summary>Sürükle-bırak sırasında bu düğüm hedef olarak vurgulanır.</summary>
    public bool IsDropTarget { get => _isDropTarget; set => Set(ref _isDropTarget, value); }
}

public sealed record FolderOption(Guid? Id, string Path)
{
    public override string ToString() => Path;
}

public sealed class EntryItem
{
    public EntryItem(VaultEntry e, string folderPath)
    {
        Entry = e;
        FolderPath = folderPath;
    }

    public VaultEntry Entry { get; }
    public Guid Id => Entry.Id;
    public string Title => Entry.Title;
    public string Subtitle => string.IsNullOrEmpty(Entry.Username) ? FolderPath : Entry.Username;
    /// <summary>Listede baş harf rozeti.</summary>
    public string Initial => string.IsNullOrWhiteSpace(Title) ? "?" : Title.Trim()[..1].ToUpper(CultureInfo.GetCultureInfo("tr-TR"));
    public string FolderPath { get; }
    public bool Favorite => Entry.Favorite;
    public override string ToString() => Title;
}

public sealed class UrlItem
{
    public UrlItem(string text)
    {
        Text = text;
        IsSafe = UrlSafety.TryGetSafeUri(text, out _);
    }

    public string Text { get; }
    public bool IsSafe { get; }
}

public sealed class GeneratorSettings : ObservableObject
{
    private int _length = 20;
    public int Length { get => _length; set => Set(ref _length, value); }
    public bool Lowercase { get; set; } = true;
    public bool Uppercase { get; set; } = true;
    public bool Digits { get; set; } = true;
    public bool Symbols { get; set; } = true;
    public bool ExcludeAmbiguous { get; set; } = true;

    public GeneratorOptions ToOptions() => new()
    {
        Length = Length, Lowercase = Lowercase, Uppercase = Uppercase, Digits = Digits, Symbols = Symbols, ExcludeAmbiguous = ExcludeAmbiguous,
    };
}

public sealed class EntryEditor : ObservableObject
{
    private string _password = "";
    private bool _showPassword;

    private string _title = "";

    public Guid? Id { get; init; }
    public string Title
    {
        get => _title;
        set
        {
            if (!Set(ref _title, value)) return;
            if (!string.IsNullOrWhiteSpace(value)) TitleField.Clear();
        }
    }
    public FieldState TitleField { get; } = new();
    public string Username { get; set; } = "";
    public string Password
    {
        get => _password;
        set { if (Set(ref _password, value)) Raise(nameof(StrengthText)); }
    }
    public string UrlsText { get; set; } = "";
    public string Notes { get; set; } = "";
    public string TagsText { get; set; } = "";
    public bool Favorite { get; set; }
    public FolderOption? Folder { get => _folder; set => Set(ref _folder, value); }
    public DateTimeOffset Created { get; init; } = DateTimeOffset.UtcNow;
    private List<FolderOption> _folderOptions = new();
    private FolderOption? _folder;
    public List<FolderOption> FolderOptions { get => _folderOptions; set => Set(ref _folderOptions, value); }
    public bool ShowPassword { get => _showPassword; set => Set(ref _showPassword, value); }
    public string StrengthText => "Güç: " + PasswordAnalyzer.ToText(PasswordAnalyzer.Evaluate(Password));

    public GeneratorSettings Generator { get; } = new();

    public VaultEntry ToEntry() => new()
    {
        Id = Id ?? Guid.NewGuid(),
        FolderId = Folder?.Id,
        Title = Title.Trim(),
        Username = Username.Trim(),
        Password = Password,
        Urls = UrlsText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
        Notes = Notes,
        Tags = TagsText.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
        Favorite = Favorite,
        Created = Created,
    };
}

public sealed class VaultViewModel : ObservableObject, IDisposable
{
    private static readonly CompareInfo Cmp = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    private readonly AppController _app;
    private readonly LocalVaultService _svc;
    private readonly DispatcherTimer _revealTimer;
    private VaultSnapshot _snapshot = new();
    private FolderNode? _selectedFolder;
    private string _search = "";
    private EntryItem? _selectedEntry;
    private EntryEditor? _editor;
    private bool _revealed;
    private string? _status;
    private bool _statusIsError;
    private bool _busy;
    private bool _disposed;

    public VaultViewModel(AppController app)
    {
        _app = app;
        _svc = app.Vault ?? throw new InvalidOperationException();
        _svc.Changed += OnChanged;
        _revealTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(app.Settings.RevealPasswordSeconds) };
        _revealTimer.Tick += (_, _) => { _revealTimer.Stop(); Revealed = false; };

        NewEntry = new RelayCommand(StartNew, () => !Busy);
        EditEntry = new RelayCommand(StartEdit, () => SelectedEntry != null && Editor == null && !Busy);
        DeleteEntry = new AsyncCommand(DeleteEntryAsync, () => SelectedEntry != null && Editor == null && !Busy);
        SaveEdit = new AsyncCommand(SaveEditAsync, () => Editor != null && !Busy);
        CancelEdit = new RelayCommand(() => Editor = null, () => Editor != null && !Busy);
        CopyUsername = new RelayCommand(() => Copy(SelectedEntry?.Entry.Username, "Kullanıcı adı"), () => !string.IsNullOrEmpty(SelectedEntry?.Entry.Username));
        CopyPassword = new RelayCommand(() => Copy(SelectedEntry?.Entry.Password, "Şifre"), () => !string.IsNullOrEmpty(SelectedEntry?.Entry.Password));
        RevealPassword = new RelayCommand(() =>
        {
            Revealed = !Revealed;
            _revealTimer.Stop();
            if (Revealed) _revealTimer.Start();
        }, () => SelectedEntry != null);
        OpenUrl = new RelayCommand(p => Open(p as string));
        NewFolder = new AsyncCommand(() => NewFolderAsync(false), () => !Busy);
        NewSubfolder = new AsyncCommand(() => NewFolderAsync(true), () => !Busy && SelectedFolder?.Kind == FolderKind.Folder);
        RenameFolder = new AsyncCommand(RenameFolderAsync, () => !Busy && SelectedFolder?.Kind == FolderKind.Folder);
        DeleteFolder = new AsyncCommand(DeleteFolderAsync, () => !Busy && SelectedFolder?.Kind == FolderKind.Folder);
        Generate = new RelayCommand(() =>
        {
            if (Editor == null) return;
            try
            {
                Editor.Password = PasswordGenerator.Generate(Editor.Generator.ToOptions());
                Editor.ShowPassword = true;
            }
            catch (CryptonException ex) { SetStatus(ex.Message, true); }
        });
        ToggleFavorite = new AsyncCommand(ToggleFavoriteAsync, () => SelectedEntry != null && Editor == null && !Busy);
        Refresh = new AsyncCommand(ReloadAsync);
        _ = ReloadAsync();
    }

    public ObservableCollection<FolderNode> Folders { get; } = new();
    public ObservableCollection<EntryItem> Entries { get; } = new();

    public FolderNode? SelectedFolder { get => _selectedFolder; private set => Set(ref _selectedFolder, value); }

    private string _folderFilter = "";

    /// <summary>Klasör ağacını yalnızca klasör adına göre süzer (kayıt listesini etkilemez).</summary>
    public string FolderFilter
    {
        get => _folderFilter;
        set { if (Set(ref _folderFilter, value)) ApplyFilter(); }
    }

    public string SearchText
    {
        get => _search;
        set { if (Set(ref _search, value)) ApplyFilter(); }
    }

    public EntryItem? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (!Set(ref _selectedEntry, value)) return;
            Revealed = false;
            _revealTimer.Stop();
            Raise(nameof(HasSelection));
            Raise(nameof(DetailUrls));
            Raise(nameof(DetailFolder));
            Raise(nameof(PasswordDisplay));
            Raise(nameof(DetailTags));
            Raise(nameof(DetailDates));
            Raise(nameof(DetailTagList));
            Raise(nameof(HasUrls));
            Raise(nameof(HasNotes));
            Raise(nameof(HasTags));
            Raise(nameof(HasUsername));
            Raise(nameof(IsFavorite));
        }
    }

    public bool HasSelection => SelectedEntry != null;
    public List<UrlItem> DetailUrls => SelectedEntry?.Entry.Urls.Select(u => new UrlItem(u)).ToList() ?? new();
    public string DetailFolder => SelectedEntry == null ? "" : (SelectedEntry.FolderPath.Length == 0 ? "(Klasörsüz)" : SelectedEntry.FolderPath);
    public string DetailTags => SelectedEntry == null ? "" : string.Join(", ", SelectedEntry.Entry.Tags);
    public List<string> DetailTagList => SelectedEntry?.Entry.Tags.ToList() ?? new();
    public bool HasUrls => SelectedEntry?.Entry.Urls.Count > 0;
    public bool HasNotes => !string.IsNullOrWhiteSpace(SelectedEntry?.Entry.Notes);
    public bool HasTags => SelectedEntry?.Entry.Tags.Count > 0;
    public bool HasUsername => !string.IsNullOrEmpty(SelectedEntry?.Entry.Username);
    public bool IsFavorite => SelectedEntry?.Entry.Favorite == true;
    public string DetailDates => SelectedEntry == null ? "" :
        $"Oluşturulma: {SelectedEntry.Entry.Created.ToLocalTime():dd.MM.yyyy HH:mm}    Değiştirilme: {SelectedEntry.Entry.Modified.ToLocalTime():dd.MM.yyyy HH:mm}";

    public bool Revealed
    {
        get => _revealed;
        set { if (Set(ref _revealed, value)) Raise(nameof(PasswordDisplay)); }
    }

    public string PasswordDisplay => SelectedEntry == null ? "" :
        SelectedEntry.Entry.Password.Length == 0 ? "(boş)" : Revealed ? SelectedEntry.Entry.Password : "••••••••••••";

    public EntryEditor? Editor
    {
        get => _editor;
        set { Set(ref _editor, value); Raise(nameof(IsEditing)); }
    }
    public bool IsEditing => Editor != null;

    public string? Status { get => _status; set => Set(ref _status, value); }
    public bool StatusIsError { get => _statusIsError; set => Set(ref _statusIsError, value); }
    public bool Busy { get => _busy; set => Set(ref _busy, value); }

    public ICommand NewEntry { get; }
    public ICommand EditEntry { get; }
    public ICommand DeleteEntry { get; }
    public ICommand SaveEdit { get; }
    public ICommand CancelEdit { get; }
    public ICommand CopyUsername { get; }
    public ICommand CopyPassword { get; }
    public ICommand RevealPassword { get; }
    public ICommand OpenUrl { get; }
    public ICommand NewFolder { get; }
    public ICommand NewSubfolder { get; }
    public ICommand RenameFolder { get; }
    public ICommand DeleteFolder { get; }
    public ICommand Generate { get; }
    public ICommand ToggleFavorite { get; }
    public ICommand Refresh { get; }

    private void SetStatus(string text, bool error = false)
    {
        Status = text;
        StatusIsError = error;
    }

    private void OnChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(async () =>
        {
            if (_disposed) return;
            // Düzenleyici açık olsa bile liste yenilenir; düzenleyicideki girişlere dokunulmaz.
            await ReloadAsync();
        });

    public async Task ReloadAsync()
    {
        try
        {
            var snap = await _svc.GetSnapshotAsync();
            if (_disposed) return;
            // Çöp kutusundaki öğeler yalnızca Çöp Kutusu ekranında görünür.
            snap.Folders.RemoveAll(f => f.IsDeleted);
            snap.Entries.RemoveAll(e => e.IsDeleted);
            _snapshot = snap;
            RebuildTree();
            ApplyFilter();
            if (Editor is { } ed)
            {
                var options = FolderOptions();
                var keep = options.FirstOrDefault(o => o.Id == ed.Folder?.Id) ?? options[0];
                ed.FolderOptions = options;
                ed.Folder = keep;
            }
        }
        catch (Exception ex)
        {
            SetStatus("Kasa yüklenemedi: " + ErrorText.ToUserMessage(ex), true);
        }
    }

    private string PathOf(Guid? folderId)
    {
        var parts = new List<string>();
        var guard = 0;
        while (folderId is Guid id && guard++ < 64)
        {
            var f = _snapshot.Folders.FirstOrDefault(x => x.Id == id);
            if (f == null) break;
            parts.Insert(0, f.Name);
            folderId = f.ParentId;
        }
        return string.Join(" / ", parts);
    }

    private void RebuildTree()
    {
        var selectedKind = SelectedFolder?.Kind ?? FolderKind.All;
        var selectedId = SelectedFolder?.Id;
        var expanded = new HashSet<Guid>();
        void Collect(IEnumerable<FolderNode> nodes)
        {
            foreach (var n in nodes)
            {
                if (n.Id is Guid g && n.IsExpanded) expanded.Add(g);
                Collect(n.Children);
            }
        }
        var firstBuild = Folders.Count == 0;
        Collect(Folders);

        Folders.Clear();
        var all = new FolderNode(this, FolderKind.All, null, "Tüm kayıtlar") { Count = _snapshot.Entries.Count };
        var fav = new FolderNode(this, FolderKind.Favorites, null, "Favoriler") { Count = _snapshot.Entries.Count(e => e.Favorite) };
        Folders.Add(all);
        Folders.Add(fav);
        var counts = _snapshot.Entries.Where(e => e.FolderId != null).GroupBy(e => e.FolderId!.Value).ToDictionary(g => g.Key, g => g.Count());
        FolderNode Build(VaultFolder f, int depth)
        {
            var n = new FolderNode(this, FolderKind.Folder, f.Id, f.Name) { Count = counts.GetValueOrDefault(f.Id) };
            n.IsExpanded = firstBuild || expanded.Contains(f.Id);
            if (depth < 64)
                foreach (var c in _snapshot.Folders.Where(x => x.ParentId == f.Id).OrderBy(x => x.Name, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true)))
                    n.Children.Add(Build(c, depth + 1));
            return n;
        }
        foreach (var root in _snapshot.Folders.Where(f => f.ParentId == null || _snapshot.Folders.All(p => p.Id != f.ParentId))
                     .OrderBy(x => x.Name, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true)))
            Folders.Add(Build(root, 0));

        FolderNode? Find(IEnumerable<FolderNode> nodes)
        {
            foreach (var n in nodes)
            {
                if (n.Kind == selectedKind && n.Id == selectedId) return n;
                var r = Find(n.Children);
                if (r != null) return r;
            }
            return null;
        }
        var sel = Find(Folders) ?? all;
        _selectedFolder = sel;
        sel.IsSelected = true;
        Raise(nameof(SelectedFolder));
    }

    internal void OnFolderSelected(FolderNode node)
    {
        SelectedFolder = node;
        ApplyFilter();
    }

    private bool Matches(string? text) => !string.IsNullOrEmpty(text) && Cmp.IndexOf(text, _search.Trim(), SearchOptions) >= 0;

    private void ApplyFilter()
    {
        var selectedId = SelectedEntry?.Id;
        var searching = !string.IsNullOrWhiteSpace(_search);
        IEnumerable<VaultEntry> list = _snapshot.Entries;

        if (searching)
        {
            // Arama yalnızca bellekte çalışır; tüm klasörlerde başlık, kullanıcı adı, URL, etiket, not ve klasör adında arar.
            list = list.Where(e => Matches(e.Title) || Matches(e.Username) || e.Urls.Any(Matches) || e.Tags.Any(Matches) || Matches(e.Notes) || Matches(PathOf(e.FolderId)));
            UpdateTreeVisibility(Folders, Matches);
        }
        else
        {
            ResetTreeVisibility(Folders);
            switch (SelectedFolder?.Kind)
            {
                case FolderKind.Favorites: list = list.Where(e => e.Favorite); break;
                case FolderKind.Folder:
                    var ids = SubtreeIds(SelectedFolder.Id!.Value);
                    list = list.Where(e => e.FolderId is Guid f && ids.Contains(f));
                    break;
            }
        }

        Entries.Clear();
        foreach (var e in list.OrderByDescending(e => e.Favorite).ThenBy(e => e.Title, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true)))
            Entries.Add(new EntryItem(e, PathOf(e.FolderId)));
        SelectedEntry = Entries.FirstOrDefault(x => x.Id == selectedId);

        if (!string.IsNullOrWhiteSpace(_folderFilter))
            UpdateTreeVisibility(Folders, name => Cmp.IndexOf(name, _folderFilter.Trim(), SearchOptions) >= 0);
    }

    private HashSet<Guid> SubtreeIds(Guid id)
    {
        var set = new HashSet<Guid> { id };
        bool added;
        do
        {
            added = false;
            foreach (var f in _snapshot.Folders)
                if (f.ParentId is Guid p && set.Contains(p) && set.Add(f.Id)) added = true;
        } while (added);
        return set;
    }

    private bool UpdateTreeVisibility(IEnumerable<FolderNode> nodes, Func<string, bool> match)
    {
        var any = false;
        foreach (var n in nodes)
        {
            var childVisible = UpdateTreeVisibility(n.Children, match);
            var visible = n.Kind != FolderKind.Folder || match(n.Name) || childVisible;
            n.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (n.Kind == FolderKind.Folder && visible) { any = true; if (childVisible) n.IsExpanded = true; }
        }
        return any;
    }

    private static void ResetTreeVisibility(IEnumerable<FolderNode> nodes)
    {
        foreach (var n in nodes)
        {
            n.Visibility = Visibility.Visible;
            ResetTreeVisibility(n.Children);
        }
    }

    private List<FolderOption> FolderOptions()
    {
        var list = new List<FolderOption> { new(null, "(Klasörsüz)") };
        list.AddRange(_snapshot.Folders.Select(f => new FolderOption(f.Id, PathOf(f.Id)))
            .OrderBy(o => o.Path, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), true)));
        return list;
    }

    private void StartNew()
    {
        var options = FolderOptions();
        var current = SelectedFolder?.Kind == FolderKind.Folder ? options.FirstOrDefault(o => o.Id == SelectedFolder.Id) : null;
        Editor = new EntryEditor
        {
            FolderOptions = options,
            Folder = current ?? options[0],
            Favorite = SelectedFolder?.Kind == FolderKind.Favorites,
        };
        SetStatus("Yeni kayıt");
    }

    private void StartEdit()
    {
        var e = SelectedEntry?.Entry;
        if (e == null) return;
        var options = FolderOptions();
        Editor = new EntryEditor
        {
            Id = e.Id,
            Title = e.Title,
            Username = e.Username,
            Password = e.Password,
            UrlsText = string.Join("\n", e.Urls),
            Notes = e.Notes,
            TagsText = string.Join(", ", e.Tags),
            Favorite = e.Favorite,
            Created = e.Created,
            FolderOptions = options,
            Folder = options.FirstOrDefault(o => o.Id == e.FolderId) ?? options[0],
        };
        Status = null;
    }

    private async Task SaveEditAsync()
    {
        var ed = Editor;
        if (ed == null) return;
        if (string.IsNullOrWhiteSpace(ed.Title))
        {
            ed.TitleField.Fail("Başlık zorunludur.");
            SetStatus("KAYDEDİLMEDİ: zorunlu alanları doldurun.", true);
            return;
        }
        var entry = ed.ToEntry();
        Busy = true;
        SetStatus("Kaydediliyor…");
        try
        {
            await _svc.SaveEntryAsync(entry);
            Editor = null;
            await ReloadAsync();
            SelectedEntry = Entries.FirstOrDefault(x => x.Id == entry.Id);
            // Yalnızca kalıcı kayıt onayı geldikten sonra:
            SetStatus("Kaydedildi.");
        }
        catch (Exception ex)
        {
            SetStatus("KAYDEDİLMEDİ: " + ErrorText.ToUserMessage(ex), true);
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task DeleteEntryAsync()
    {
        var e = SelectedEntry;
        if (e == null) return;
        if (!Dialogs.Confirm("Kaydı sil", $"\"{e.Title}\" kaydı çöp kutusuna taşınsın mı?\n\n30 gün içinde Çöp Kutusu ekranından geri getirebilirsiniz.", "Çöp kutusuna taşı", danger: true)) return;
        await RunAsync(() => _svc.DeleteEntryAsync(e.Id), "Kayıt çöp kutusuna taşındı (30 gün geri getirilebilir).");
    }

    /// <summary>
    /// Sürükle-bırak: klasöre bırakılan kayıt o klasöre taşınır, "Tüm kayıtlar"a bırakılan klasörden çıkar,
    /// "Favoriler"e bırakılan favorilere eklenir.
    /// </summary>
    public async Task DropEntryAsync(Guid entryId, FolderNode target)
    {
        var e = _snapshot.Entries.FirstOrDefault(x => x.Id == entryId);
        if (e == null || Busy) return;
        var copy = LocalVaultService.Clone(e);
        string message;
        switch (target.Kind)
        {
            case FolderKind.Folder:
                if (e.FolderId == target.Id) return;
                copy.FolderId = target.Id;
                message = $"\"{e.Title}\" → {PathOf(target.Id)} klasörüne taşındı.";
                break;
            case FolderKind.All:
                if (e.FolderId == null) return;
                copy.FolderId = null;
                message = $"\"{e.Title}\" klasörden çıkarıldı (Klasörsüz).";
                break;
            default:
                if (e.Favorite) return;
                copy.Favorite = true;
                message = $"\"{e.Title}\" favorilere eklendi.";
                break;
        }
        await RunAsync(() => _svc.SaveEntryAsync(copy), message);
    }

    private async Task ToggleFavoriteAsync()
    {
        var e = SelectedEntry?.Entry;
        if (e == null) return;
        var copy = LocalVaultService.Clone(e);
        copy.Favorite = !copy.Favorite;
        await RunAsync(() => _svc.SaveEntryAsync(copy), copy.Favorite ? "Favorilere eklendi." : "Favorilerden çıkarıldı.");
    }

    private async Task NewFolderAsync(bool sub)
    {
        var parent = sub && SelectedFolder?.Kind == FolderKind.Folder ? SelectedFolder.Id : null;
        var name = Dialogs.Input(sub ? "Alt klasör" : "Yeni klasör", parent != null ? $"\"{PathOf(parent)}\" içinde yeni klasör adı:" : "Klasör adı:");
        if (string.IsNullOrWhiteSpace(name)) return;
        await RunAsync(() => _svc.SaveFolderAsync(new VaultFolder { Name = name.Trim(), ParentId = parent }), "Klasör oluşturuldu.");
    }

    private async Task RenameFolderAsync()
    {
        var node = SelectedFolder;
        var f = _snapshot.Folders.FirstOrDefault(x => x.Id == node?.Id);
        if (f == null) return;
        var name = Dialogs.Input("Klasörü yeniden adlandır", "Yeni ad:", f.Name);
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == f.Name) return;
        await RunAsync(() => _svc.SaveFolderAsync(new VaultFolder { Id = f.Id, ParentId = f.ParentId, Name = name.Trim() }), "Klasör yeniden adlandırıldı.");
    }

    private async Task DeleteFolderAsync()
    {
        var node = SelectedFolder;
        if (node?.Id is not Guid id) return;
        var ids = SubtreeIds(id);
        var entryCount = _snapshot.Entries.Count(e => e.FolderId is Guid f && ids.Contains(f));
        var subCount = ids.Count - 1;
        bool ok;
        if (entryCount > 0 || subCount > 0)
            ok = Dialogs.Confirm("Klasörü sil",
                $"\"{PathOf(id)}\" klasörü silinecek.\n\nBununla birlikte {subCount} alt klasör ve {entryCount} kayıt da çöp kutusuna taşınacak. " +
                "30 gün içinde Çöp Kutusu ekranından hepsini birlikte geri getirebilirsiniz; sonra kalıcı olarak silinirler.",
                "Klasörü ve içeriğini sil", danger: true,
                requireCheck: $"İçindeki {entryCount} kaydın ve {subCount} alt klasörün de silineceğini anlıyorum.");
        else
            ok = Dialogs.Confirm("Klasörü sil", $"Boş \"{node.Name}\" klasörü çöp kutusuna taşınsın mı?", "Çöp kutusuna taşı", danger: true);
        if (!ok) return;
        await RunAsync(() => _svc.DeleteFolderAsync(id), "Klasör çöp kutusuna taşındı (30 gün geri getirilebilir).");
    }

    private async Task RunAsync(Func<Task<long>> op, string success)
    {
        Busy = true;
        SetStatus("Kaydediliyor…");
        try
        {
            await op();
            await ReloadAsync();
            SetStatus(success);
        }
        catch (Exception ex)
        {
            SetStatus("İŞLEM YAPILMADI: " + ErrorText.ToUserMessage(ex), true);
        }
        finally
        {
            Busy = false;
        }
    }

    private void Copy(string? text, string what)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            _app.CopySensitive(text);
            SetStatus($"{what} panoya kopyalandı; {_app.Settings.ClipboardClearSeconds} sn sonra (başka bir şey kopyalamadıysanız) temizlenecek.");
        }
        catch (Exception)
        {
            SetStatus("Panoya erişilemedi (başka bir program panoyu kilitlemiş olabilir).", true);
        }
    }

    private void Open(string? url)
    {
        if (!UrlSafety.TryGetSafeUri(url, out var uri))
        {
            SetStatus("Bu bağlantı açılmadı: yalnızca doğrulanmış http/https bağlantıları açılabilir.", true);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(uri!.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            SetStatus("Varsayılan tarayıcı açılamadı.", true);
        }
    }

    /// <summary>Kilitlenince görünüm verisi bırakılır (yönetilen bellekte tam temizlik garanti edilemez).</summary>
    public void Dispose()
    {
        _disposed = true;
        _svc.Changed -= OnChanged;
        _revealTimer.Stop();
        Editor = null;
        _selectedEntry = null;
        Entries.Clear();
        Folders.Clear();
        _snapshot = new VaultSnapshot();
    }
}
