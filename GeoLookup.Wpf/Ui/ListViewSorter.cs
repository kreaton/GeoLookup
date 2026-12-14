using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace GeoLookup.Ui;

/// <summary>
/// Click-to-sort for a ListView with a GridView. Click a header to sort ascending, click again for descending.
/// The sort key is the column's <c>Sort.Path</c> attached property, or its DisplayMemberBinding path,
/// so a column can show formatted text ("1,31 km") while sorting on the underlying number.
/// The sort survives ItemsSource being replaced (new search results).
/// </summary>
public static class Sort
{
    public static readonly DependencyProperty PathProperty =
        DependencyProperty.RegisterAttached("Path", typeof(string), typeof(Sort), new PropertyMetadata(null));
    public static string? GetPath(GridViewColumn c) => (string?)c.GetValue(PathProperty);
    public static void SetPath(GridViewColumn c, string? value) => c.SetValue(PathProperty, value);

    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(Sort), new PropertyMetadata(false, OnEnabledChanged));
    public static bool GetEnabled(ListView lv) => (bool)lv.GetValue(EnabledProperty);
    public static void SetEnabled(ListView lv, bool value) => lv.SetValue(EnabledProperty, value);

    private sealed class State
    {
        public GridViewColumn? Column;
        public string? Path;
        public ListSortDirection Direction;
        public object? OriginalHeader;
    }

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(State), typeof(Sort));

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListView lv || e.NewValue is not true) return;
        lv.SetValue(StateProperty, new State());
        lv.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnHeaderClick));
        DependencyPropertyDescriptor.FromProperty(ItemsControl.ItemsSourceProperty, typeof(ListView))
            .AddValueChanged(lv, (_, _) => Apply(lv));
    }

    private static void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } column, Role: not GridViewColumnHeaderRole.Padding }) return;
        var lv = (ListView)sender;
        var state = (State)lv.GetValue(StateProperty);
        string? path = GetPath(column) ?? (column.DisplayMemberBinding as Binding)?.Path.Path;
        if (path is null) return;

        if (state.Column == column)
            state.Direction = state.Direction == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        else
        {
            if (state.Column is not null) state.Column.Header = state.OriginalHeader; // remove old arrow
            state.Column = column;
            state.OriginalHeader = column.Header;
            state.Direction = ListSortDirection.Ascending;
        }
        state.Path = path;
        column.Header = $"{state.OriginalHeader} {(state.Direction == ListSortDirection.Ascending ? "▲" : "▼")}";
        Apply(lv);
    }

    private static void Apply(ListView lv)
    {
        var state = (State?)lv.GetValue(StateProperty);
        if (state?.Path is null || lv.ItemsSource is null) return;
        if (CollectionViewSource.GetDefaultView(lv.ItemsSource) is ListCollectionView view)
            view.CustomSort = new PathComparer(state.Path, state.Direction);
    }

    /// <summary>Fast comparer on a (dotted) property path; blanks and nulls always sort last.</summary>
    private sealed class PathComparer(string path, ListSortDirection direction) : IComparer
    {
        private readonly string[] _parts = path.Split('.');
        private readonly Dictionary<(Type, string), PropertyInfo?> _props = [];
        private readonly int _sign = direction == ListSortDirection.Ascending ? 1 : -1;

        public int Compare(object? x, object? y)
        {
            object? a = Get(x), b = Get(y);
            bool aBlank = a is null || a is string { Length: 0 }, bBlank = b is null || b is string { Length: 0 };
            if (aBlank || bBlank) return aBlank == bBlank ? 0 : aBlank ? 1 : -1;
            int c = a is string sa && b is string sb
                ? string.Compare(sa, sb, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase)
                : Comparer.Default.Compare(a, b);
            return _sign * c;
        }

        private object? Get(object? o)
        {
            foreach (var part in _parts)
            {
                if (o is null) return null;
                var key = (o.GetType(), part);
                if (!_props.TryGetValue(key, out var pi)) _props[key] = pi = key.Item1.GetProperty(part);
                o = pi?.GetValue(o);
            }
            return o;
        }
    }
}
