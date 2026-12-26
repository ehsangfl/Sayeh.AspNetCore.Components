using Sayeh.AspNetCore.Components.DataGrid.Infrastructure;

namespace Sayeh.AspNetCore.Components.Test;

/// <summary>A node of the picker's tree: a group (root) or a leaf under it.</summary>
public interface IHierarchyTestNode
{
    string Name { get; }
}

public class HierarchyTestGroup : IHierarchyTestNode
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<HierarchyTestLeaf> Leaves { get; } = new();
}

public class HierarchyTestLeaf : IHierarchyTestNode
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public HierarchyTestGroup? Group { get; set; }
}

/// <summary>A grid row pointing at a leaf by ID, with the leaf itself as a typed navigation (like an entity's FK and navigation).</summary>
public class HierarchyTestRow
{
    public int LeafId { get; set; }
    public HierarchyTestLeaf? Leaf { get; set; }
    public bool Flag { get; set; }
}

/// <summary>
/// <see cref="SayehHierarchyColumn{TItem, TValue, TOption}"/> with an interface as TOption (groups as roots, leaves under them),
/// as an admin grid picks a property under its property group.
/// </summary>
[TestClass]
public class SayehHierarchyColumnTest : TestBase
{

    private static (List<IHierarchyTestNode> Items, HierarchyTestLeaf Warranty) Tree()
    {
        // The group's ID is 0, like the "other" property group
        var group = new HierarchyTestGroup { Id = 0, Name = "Other" };
        var warranty = new HierarchyTestLeaf { Id = 58, Name = "Warranty", Group = group };
        var color = new HierarchyTestLeaf { Id = 59, Name = "Color", Group = group };
        group.Leaves.AddRange(new[] { warranty, color });
        return (new List<IHierarchyTestNode> { group, warranty, color }, warranty);
    }

    private static int NodeValue(IHierarchyTestNode node) => node is HierarchyTestLeaf leaf ? leaf.Id : -1;

    private IRenderedComponent<SayehDataGrid<HierarchyTestRow>> RenderGrid(List<HierarchyTestRow> rows, List<IHierarchyTestNode> items,
                                                                          Action<DataGridBeginEditEventArgs<HierarchyTestRow>>? cellBeginEdit = null)
    {
        RenderFragment columns = builder =>
        {
            var seq = 0;
            builder.OpenComponent(seq++, typeof(SayehHierarchyColumn<HierarchyTestRow, int, IHierarchyTestNode>));
            builder.AddAttribute(seq++, "Items", (IEnumerable<IHierarchyTestNode>)items);
            builder.AddAttribute(seq++, "Property", (System.Linq.Expressions.Expression<Func<HierarchyTestRow, int>>)(f => f.LeafId));
            builder.AddAttribute(seq++, "SelectedItem", (System.Linq.Expressions.Expression<Func<HierarchyTestRow, IHierarchyTestNode>>)(f => f.Leaf!));
            builder.AddAttribute(seq++, "ValueMember", (Func<IHierarchyTestNode, int>)NodeValue);
            builder.AddAttribute(seq++, "DisplayMember", (Func<IHierarchyTestNode, string>)(n => n?.Name ?? ""));
            builder.AddAttribute(seq++, "Parent", (Func<IHierarchyTestNode, IHierarchyTestNode?>)(n => (n as HierarchyTestLeaf)?.Group));
            builder.AddAttribute(seq++, "Children", (Func<IHierarchyTestNode, IEnumerable<IHierarchyTestNode>>)(n => (n as HierarchyTestGroup)?.Leaves ?? Enumerable.Empty<IHierarchyTestNode>()));
            builder.CloseComponent();
            builder.OpenComponent(seq++, typeof(SayehCheckboxColumn<HierarchyTestRow>));
            builder.AddAttribute(seq++, "Property", (System.Linq.Expressions.Expression<Func<HierarchyTestRow, bool>>)(f => f.Flag));
            builder.CloseComponent();
        };
        return Render<SayehDataGrid<HierarchyTestRow>>(parameters =>
        {
            parameters.Add(p => p.Items, rows).AddChildContent(columns);
            if (cellBeginEdit is not null)
                parameters.Add(p => p.CellBeginEdit, cellBeginEdit);
        });
    }

    /// <summary>Selects the first data row and double-clicks it into edit mode.</summary>
    private static async Task EditFirstRow(IRenderedComponent<SayehDataGrid<HierarchyTestRow>> cut)
    {
        await cut.InvokeAsync(() => cut.Instance.RefreshDataAsync());
        var row = cut.FindAll("tr[row-type='default']").First();
        await row.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await cut.FindAll("tr[row-type='default']").First().DoubleClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
    }

    [TestMethod]
    public async Task BeginEdit_PickerShowsTheRowsCurrentLeaf()
    {
        var (items, warranty) = Tree();
        var rows = new List<HierarchyTestRow> { new() { LeafId = warranty.Id, Leaf = warranty } };
        var cut = RenderGrid(rows, items);

        await EditFirstRow(cut);

        var picker = cut.FindComponent<SayehHierarchyPicker<IHierarchyTestNode>>();
        Assert.AreSame(warranty, picker.Instance.SelectedItem, "the editor starts at the row's leaf");
    }

    [TestMethod]
    public async Task BeginEdit_PickerFillsTheCell()
    {
        var (items, warranty) = Tree();
        var cut = RenderGrid(new List<HierarchyTestRow> { new() { LeafId = warranty.Id, Leaf = warranty } }, items);

        await EditFirstRow(cut);

        StringAssert.Contains(cut.Find("fluent-text-field").GetAttribute("style"), "min-width: 100%");
    }

    [TestMethod]
    public void Picker_WithoutWidth_LeavesTheFieldsWidthToTheTheme()
    {
        var (items, _) = Tree();
        var cut = Render<SayehHierarchyPicker<IHierarchyTestNode>>(p => p
            .Add(x => x.Items, items)
            .Add(x => x.DisplayMember, n => n.Name)
            .Add(x => x.ValueMember, n => NodeValue(n).ToString()));

        Assert.IsFalse(cut.Find("fluent-text-field").GetAttribute("style")?.Contains("width") ?? false);
        Assert.IsFalse(cut.Find(".fluent-autocomplete-multiselect").GetAttribute("style")?.Contains("width") ?? false);
    }

    [TestMethod]
    public async Task BeginEdit_NewRowWithZeroDoesNotPickTheGroupWithIdZero()
    {
        var (items, _) = Tree();
        var rows = new List<HierarchyTestRow> { new() { LeafId = 0 } };
        var cut = RenderGrid(rows, items);

        await EditFirstRow(cut);

        var picker = cut.FindComponent<SayehHierarchyPicker<IHierarchyTestNode>>();
        Assert.IsNull(picker.Instance.SelectedItem);
    }

    [TestMethod]
    public async Task CommitWithoutTouchingThePicker_KeepsTheRowsLeaf()
    {
        var (items, warranty) = Tree();
        var rows = new List<HierarchyTestRow> { new() { LeafId = warranty.Id, Leaf = warranty } };
        var cut = RenderGrid(rows, items);

        await EditFirstRow(cut);
        var row = cut.FindComponent<SayehDataGridRow<HierarchyTestRow>>();
        await cut.InvokeAsync(() => cut.Instance.EndEdit(row.Instance, EditActionEnum.Commit));

        Assert.AreEqual(warranty.Id, rows[0].LeafId);
        Assert.AreSame(warranty, rows[0].Leaf);
    }

    [TestMethod]
    public async Task CellBeginEditCancel_LeavesTheColumnReadonlyInTheEditedRow()
    {
        var (items, warranty) = Tree();
        var rows = new List<HierarchyTestRow> { new() { LeafId = warranty.Id, Leaf = warranty } };
        DataGridBeginEditEventArgs<HierarchyTestRow>? seen = null;
        var cut = RenderGrid(rows, items, e =>
        {
            seen = e;
            if (e.PropertyName == nameof(HierarchyTestRow.LeafId))
                e.Cancel = true;
        });

        await EditFirstRow(cut);

        Assert.IsNotNull(seen, "CellBeginEdit was raised");
        Assert.AreSame(rows[0], seen!.Item, "for the edited row");
        Assert.AreEqual(0, cut.FindComponents<SayehHierarchyPicker<IHierarchyTestNode>>().Count, "the cancelled cell renders no editor");
    }
}
