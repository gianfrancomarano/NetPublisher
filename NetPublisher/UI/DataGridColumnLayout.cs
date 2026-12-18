using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NetPublisher.Models;
using NetPublisher.Services;

namespace NetPublisher.UI
{
    /// <summary>
    /// Rende persistente il ridimensionamento delle colonne di una <see cref="DataGrid"/>.
    /// Le larghezze sono salvate in <see cref="PreferencesStore"/> (tabella Preferences) e
    /// ripristinate ad ogni avvio. Le colonne sono identificate dalla loro intestazione.
    /// </summary>
    public static class DataGridColumnLayout
    {
        private static readonly ConditionalWeakTable<DataGrid, Tracker> Trackers =
            new ConditionalWeakTable<DataGrid, Tracker>();

        /// <summary>
        /// Attiva salvataggio e ripristino delle larghezze delle colonne per la griglia indicata.
        /// </summary>
        /// <param name="grid">Griglia da rendere persistente.</param>
        /// <param name="gridId">Identificatore stabile dello schema di colonne (es. "FtpExplorer.gridItems").</param>
        public static void Track(DataGrid grid, string gridId)
        {
            if (grid == null || string.IsNullOrWhiteSpace(gridId)) return;
            Trackers.GetOrCreateValue(grid).Attach(grid, gridId.Trim());
        }

        private sealed class Tracker
        {
            private readonly HashSet<DataGridColumn> _hooked = new HashSet<DataGridColumn>();
            private readonly DispatcherTimer _debounce;
            private DataGrid _grid;
            private string _gridId;
            private bool _restored;

            public Tracker()
            {
                _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                _debounce.Tick += (s, e) =>
                {
                    _debounce.Stop();
                    Persist();
                };
            }

            public void Attach(DataGrid grid, string gridId)
            {
                if (_grid != null) return;
                _grid = grid;
                _gridId = gridId;
                _grid.Loaded += Grid_Loaded;
                _grid.Unloaded += Grid_Unloaded;
                if (_grid.IsLoaded)
                    Restore();
            }

            private void Grid_Loaded(object sender, RoutedEventArgs e) => Restore();

            private void Grid_Unloaded(object sender, RoutedEventArgs e)
            {
                _debounce.Stop();
                Persist();
            }

            private void Restore()
            {
                if (_restored || _grid == null) return;
                _restored = true;
                var saved = GetSaved();
                if (saved.Count > 0)
                {
                    foreach (var column in _grid.Columns)
                    {
                        var state = FindState(saved, column);
                        if (state != null)
                            ApplyState(column, state);
                    }
                }
                HookColumns();
            }

            private void HookColumns()
            {
                if (_grid == null) return;
                var descriptor = DependencyPropertyDescriptor.FromProperty(
                    DataGridColumn.WidthProperty, typeof(DataGridColumn));
                if (descriptor == null) return;
                foreach (var column in _grid.Columns)
                {
                    if (_hooked.Add(column))
                        descriptor.AddValueChanged(column, Column_WidthChanged);
                }
            }

            private void Column_WidthChanged(object sender, EventArgs e)
            {
                _debounce.Stop();
                _debounce.Start();
            }

            private List<GridColumnLayout> GetSaved()
            {
                var store = PreferencesStore.Instance;
                if (store == null) return new List<GridColumnLayout>();
                try
                {
                    return store.GetGridColumns(_gridId).ToList();
                }
                catch
                {
                    return new List<GridColumnLayout>();
                }
            }

            private static GridColumnLayout FindState(IList<GridColumnLayout> saved, DataGridColumn column)
            {
                var key = ColumnKey(column);
                if (string.IsNullOrEmpty(key)) return null;
                return saved.FirstOrDefault(c => c != null
                    && string.Equals(c.Column, key, StringComparison.Ordinal));
            }

            private void Persist()
            {
                if (_grid == null) return;
                var store = PreferencesStore.Instance;
                if (store == null) return;
                try
                {
                    var list = new List<GridColumnLayout>();
                    foreach (var column in _grid.Columns)
                    {
                        var key = ColumnKey(column);
                        if (string.IsNullOrEmpty(key)) continue;
                        list.Add(ToState(column, key));
                    }
                    if (list.Count == 0) return;
                    store.SaveGridColumns(_gridId, list);
                }
                catch
                {
                    // persistenza best-effort
                }
            }

            private GridColumnLayout ToState(DataGridColumn column, string key)
            {
                var width = column.Width;
                return new GridColumnLayout
                {
                    Grid = _gridId,
                    Column = key,
                    Unit = width.UnitType.ToString(),
                    Value = width.Value,
                    DisplayValue = width.IsAbsolute ? width.Value : width.DisplayValue
                };
            }

            private static void ApplyState(DataGridColumn column, GridColumnLayout state)
            {
                switch (state.Unit)
                {
                    case "Star":
                        column.Width = new DataGridLength(state.Value > 0 ? state.Value : 1d, DataGridLengthUnitType.Star);
                        break;
                    case "Auto":
                        column.Width = DataGridLength.Auto;
                        break;
                    case "SizeToHeader":
                        column.Width = DataGridLength.SizeToHeader;
                        break;
                    case "SizeToCells":
                        column.Width = DataGridLength.SizeToCells;
                        break;
                    default:
                        var pixels = state.DisplayValue > 0 ? state.DisplayValue : state.Value;
                        if (pixels > 0)
                            column.Width = new DataGridLength(pixels);
                        break;
                }
            }
        }

        private static string ColumnKey(DataGridColumn column)
        {
            if (column == null) return "";
            var header = column.Header != null ? column.Header.ToString() : "";
            return string.IsNullOrWhiteSpace(header) ? "" : header.Trim();
        }
    }
}
