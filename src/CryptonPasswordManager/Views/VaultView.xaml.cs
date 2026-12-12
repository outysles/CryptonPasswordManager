using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Crypton.App.ViewModels;

namespace Crypton.App.Views;

/// <summary>
/// Kasa görünümü. Pencere daraldıkça yerleşim uyarlanır:
/// geniş = üç sütun, orta = klasörler gizlenir (☰ ile açılır), dar = liste ve ayrıntı tek sütunda.
/// </summary>
public partial class VaultView : UserControl
{
    private enum Layout { Wide, Medium, Narrow }

    private Layout _layout = Layout.Wide;
    private bool _foldersOpen;
    private bool _narrowShowDetail;
    private VaultViewModel? _vm;

    public VaultView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
            _vm = DataContext as VaultViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVmChanged;
        };
        InputBindings.Add(new KeyBinding(new Crypton.App.Mvvm.RelayCommand(() => { Search.Focus(); Search.SelectAll(); }), Key.F, ModifierKeys.Control));
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VaultViewModel.IsEditing) && _vm != null && _layout == Layout.Narrow)
        {
            _narrowShowDetail = _vm.IsEditing || _vm.HasSelection;
            Apply();
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var w = e.NewSize.Width;
        var layout = w >= 1000 ? Layout.Wide : w >= 680 ? Layout.Medium : Layout.Narrow;
        if (layout == _layout && e.WidthChanged && _layout != Layout.Wide) { Apply(); return; }
        _layout = layout;
        Apply();
    }

    private void Apply()
    {
        var gl = new GridLength(0);
        switch (_layout)
        {
            case Layout.Wide:
                FolderCol.Width = new GridLength(240);
                Split1.Width = new GridLength(4);
                ListCol.Width = new GridLength(340);
                Split2.Width = new GridLength(4);
                DetailCol.Width = new GridLength(1, GridUnitType.Star);
                FolderToggle.Visibility = Visibility.Collapsed;
                BackButton.Visibility = Visibility.Collapsed;
                break;
            case Layout.Medium:
                FolderCol.Width = _foldersOpen ? new GridLength(200) : gl;
                Split1.Width = _foldersOpen ? new GridLength(4) : gl;
                ListCol.Width = new GridLength(Math.Max(220, ActualWidth * 0.36));
                Split2.Width = new GridLength(4);
                DetailCol.Width = new GridLength(1, GridUnitType.Star);
                FolderToggle.Visibility = Visibility.Visible;
                BackButton.Visibility = Visibility.Collapsed;
                break;
            case Layout.Narrow:
                FolderCol.Width = _foldersOpen && !_narrowShowDetail ? new GridLength(Math.Min(200, ActualWidth * 0.45)) : gl;
                Split1.Width = gl;
                Split2.Width = gl;
                ListCol.Width = _narrowShowDetail ? gl : new GridLength(1, GridUnitType.Star);
                DetailCol.Width = _narrowShowDetail ? new GridLength(1, GridUnitType.Star) : gl;
                FolderToggle.Visibility = Visibility.Visible;
                BackButton.Visibility = Visibility.Visible;
                break;
        }
    }

    // ---------------- Sürükle-bırak: kayıt → klasör ----------------

    private const string EntryFormat = "CryptonPasswordManager.EntryId";
    private Point? _dragStart;
    private FolderNode? _dropHighlight;

    private void EntryList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = FindParent<ListBoxItem>(e.OriginalSource as DependencyObject) != null ? e.GetPosition(EntryList) : null;
    }

    private void EntryList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(EntryList);
        if (Math.Abs(pos.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        if (FindParent<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext is not EntryItem item) return;
        // Yalnızca kayıt kimliği taşınır; uygulama dışına (başka programa) bırakılsa bile içerik sızmaz.
        var data = new DataObject(EntryFormat, item.Id.ToString());
        DragDrop.DoDragDrop(EntryList, data, DragDropEffects.Move);
        SetDropHighlight(null);
    }

    private FolderNode? NodeUnder(DragEventArgs e) =>
        FindParent<TreeViewItem>(e.OriginalSource as DependencyObject)?.DataContext as FolderNode;

    private void Tree_DragOver(object sender, DragEventArgs e)
    {
        var node = e.Data.GetDataPresent(EntryFormat) ? NodeUnder(e) : null;
        e.Effects = node != null ? DragDropEffects.Move : DragDropEffects.None;
        SetDropHighlight(node);
        e.Handled = true;
    }

    private void Tree_DragLeave(object sender, DragEventArgs e) => SetDropHighlight(null);

    private async void Tree_Drop(object sender, DragEventArgs e)
    {
        var node = NodeUnder(e);
        SetDropHighlight(null);
        if (node == null || _vm == null || e.Data.GetData(EntryFormat) is not string s || !Guid.TryParse(s, out var id)) return;
        e.Handled = true;
        await _vm.DropEntryAsync(id, node);
    }

    private void SetDropHighlight(FolderNode? node)
    {
        if (ReferenceEquals(_dropHighlight, node)) return;
        if (_dropHighlight != null) _dropHighlight.IsDropTarget = false;
        _dropHighlight = node;
        if (node != null) node.IsDropTarget = true;
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
            ? System.Windows.Media.VisualTreeHelper.GetParent(d)
            : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    /// <summary>Sağ tıklanan klasörü önce seçer; bağlam menüsü işlemleri o klasöre uygulanır.</summary>
    private void Tree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d != null && d is not TreeViewItem) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        if (d is TreeViewItem item)
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    private void FolderToggle_Click(object sender, RoutedEventArgs e)
    {
        _foldersOpen = !_foldersOpen;
        Apply();
    }

    private void EntryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_layout == Layout.Narrow && EntryList.SelectedItem != null && e.AddedItems.Count > 0)
        {
            _narrowShowDetail = true;
            Apply();
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _narrowShowDetail = false;
        Apply();
    }
}
