using Ravia.Controls;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCM16CompositePartsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneCM16CompositePartsTestsSupport
{
    internal const uint GridHeaderCellSalt = 0x4447_4843u;
    internal const uint GridBodyRowSalt = 0x4447_4252u;
    internal const uint GridBodyCellSalt = 0x4447_4243u;

    internal sealed class CountingStyleProvider(IStyleProvider inner) : IStyleProvider
    {
        private readonly Dictionary<ulong, int> _partCounts = new();

        public DesignSystemId Id => inner.Id;
        public string Name => inner.Name;
        public uint Version => inner.Version;
        public bool HasTarget(StyleTargetId target) => inner.HasTarget(target);
        public bool HasPublicClass(StyleClassId classId) => inner.HasPublicClass(classId);

        public void ResetCounts() => _partCounts.Clear();

        public int GetPartCalls(StylePartId part) => _partCounts.TryGetValue(part.Value, out int n) ? n : 0;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Part.IsValid && key.Scope == StyleScopeId.None && key.Variant == StyleVariantId.None && key.State == StyleConditionBucket.Base && key.Breakpoint == StyleBreakpointBucket.None)
            {
                _partCounts[key.Part.Value] = (_partCounts.TryGetValue(key.Part.Value, out int cur) ? cur : 0) + 1;
            }

            return inner.TryApplyRule(in key, ref target, ref impact);
        }

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) =>
            inner.TryApplyPublicClass(classId, state, breakpoint, ref target, ref impact);
    }

    internal sealed class DataGridPartsScene : RaviaComponent
    {
        private static readonly DataGridSortDescriptor[] s_sorts = [new(1, DataGridSortDirection.Ascending)];
        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_hdr =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, $"H{ctx.ColumnIndex}");
            };
        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cell =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext ctx) =>
            {
                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, $"R{ctx.RowIndex}C{ctx.ColumnIndex}");
            };

        public bool WrapInRtl { get; set; }
        public bool MeasuredMode { get; set; }
        public ComponentId GridId { get; private set; }
        public DataGrid? MountedGrid { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            using (WrapInRtl ? b.PushDirection(TextDirection.Rtl) : default)
            {
                _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(400f) });
                if (!b.TryGetChild(b.OwnerId, 1u, 1u, out DataGrid? g, out ComponentId gId))
                {
                    g = new DataGrid();
                    gId = b.MountChild(b.OwnerId, 1u, 1u, g);
                }

                g.RowCount = 20;
                g.ColumnCount = 6;
                g.RowHeaderWidth = 48f;
                g.SortMode = DataGridSortMode.Single;
                g.SortDescriptors = s_sorts;
                g.RowHeightMode = MeasuredMode ? DataGridRowHeightMode.Measured : DataGridRowHeightMode.Fixed;
                g.Selection = new DataGridCellRange(new DataGridCell(0, 0), new DataGridCell(0, 0));
                g.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, b.OwnerId, s_hdr, 1u);
                g.CellTemplate = new RenderFragment<DataGridCellContext>(this, b.OwnerId, s_cell, 2u);
                g.Style = StyleOverride.Empty.WithHeight(Dimension.Px(380f));
                GridId = gId;
                MountedGrid = g;
                b.RenderChild(g, gId, paramsChanged: true);
                b.CloseCol();
            }
        }
    }
}
