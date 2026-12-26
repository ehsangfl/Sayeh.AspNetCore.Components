
using Microsoft.FluentUI.AspNetCore.Components;
using Sayeh.Essentials.Core;
using System.ComponentModel;
using System.Linq;

namespace Sayeh.AspNetCore.Components;

partial class SayehHierarchyPicker<TItem> where TItem : class
{

    #region Fields

    FluentAutocomplete<TItem> _autocomplete = default!;
    private TItem? _internalSelectedItem;

    #endregion

    #region Properties

    [Parameter]
    public Func<TItem, IEnumerable<TItem>>? Children { get; set; }

    [Parameter]
    public TItem? SelectedItem { get; set; }

    [Parameter]
    public RenderFragment<TItem>? ItemTemplate { get; set; }

    [Parameter]
    public RenderFragment<TItem>? TreeItemTemplate { get; set; }

    [Parameter]
    public RenderFragment? TreeChildContent { get; set; }

    /// <summary>
    /// Lazy-loads the tree dialog's nodes (children are rendered only when their parent is expanded).
    /// <c>null</c> (default) decides automatically: enabled when <see cref="Items"/> has more than
    /// <see cref="LazyLoadThreshold"/> items. Set <c>true</c>/<c>false</c> to force it.
    /// </summary>
    [Parameter]
    public bool? Virtualize { get; set; }

    /// <summary>
    /// Item count above which lazy loading is enabled when <see cref="Virtualize"/> is <c>null</c>.
    /// </summary>
    [Parameter]
    public int LazyLoadThreshold { get; set; } = 100;

    [Parameter]
    public Func<TItem, TItem?>? Parent { get; set; }

    [Inject]
    public IDialogService DialogService { get; set; } = default!;

    [Parameter]
    public EventCallback<OptionsSearchEventArgs<TItem>> Filter { get; set; }

    //
    // Summary:
    //     Gets or sets the function used to determine which text to display for each option.
    [Parameter]
    public virtual Func<TItem, string?> DisplayMember { get; set; } = default!;

    //
    // Summary:
    //     Gets or sets the function used to determine which value to return for the selected
    //     item. Only for Microsoft.FluentUI.AspNetCore.Components.FluentListbox`1 and Microsoft.FluentUI.AspNetCore.Components.FluentSelect`1
    //     components.
    [Parameter]
    [EditorRequired]
    public virtual Func<TItem, string?>? ValueMember { get; set; } = default!;

    /// <summary>
    /// Set flatten items, the TreeView dialog uses TreeItems property or if its null, find nodes by parent and child properties
    /// </summary>
    [Parameter]
    [EditorRequired]
    public IEnumerable<TItem> Items { get; set; } = default!;

    /// <summary>
    /// Set Hierarchical items, if is null, tree items calculated based on Parent/Children property
    /// </summary>
    [Parameter]
    public IEnumerable<TItem> TreeItems { get; set; } = default!;

    [Parameter]
    public string? Label { get; set; }

    /// <summary>
    /// The field's width (e.g. <c>100%</c> to fill its container). <c>null</c> (default) sets none, so the field is as wide as
    /// the theme's other text fields; <see cref="FluentAutocomplete{TOption}"/> alone would fill its container.
    /// </summary>
    [Parameter]
    public string? Width { get; set; }

    #endregion

    #region Events

    [Parameter]
    public EventCallback<TItem?> SelectedItemChanged { get; set; }

    #endregion

    #region Initialize
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        _internalSelectedItem = SelectedItem;
        EnsureItemIsKnown(_internalSelectedItem);
    }

    #endregion

    #region Functions

    async void OpenDialog()
    {
        await _autocomplete.CloseDropdownAsync();
        var parameter = new DialogParameters<TItem>()
        {
            Modal = true,
            Content = _internalSelectedItem,
            Title = Label ?? Resources.SelectFromTree,
        };

        parameter["Parameters"] = new HierarchyDialog<TItem>.Parameters(
            TreeItems ?? (Parent is null ? Items : Items?.Where(w => Parent?.Invoke(w) is null)),
            Parent,
            Children,
            TreeItemTemplate.Or(ItemTemplate),
            TreeChildContent,
            DisplayMember,
            ShouldVirtualize());

        //DialogService.CreateDialogCallback(this, TreeCallback);
        var reference = await DialogService.ShowDialogAsync<TItem>(typeof(HierarchyDialog<TItem>), _internalSelectedItem!, parameter);
        var result = await reference.Result;
        await TreeCallback(result);
    }

    /// <summary>
    /// Resolved once per dialog open (the dialog seeds it in OnInitialized), so the tree's mode never
    /// flips while it is displayed - switching it on a live tree would collapse/re-render every node.
    /// Counting stops at the threshold, so a large lazy enumerable is not fully enumerated.
    /// </summary>
    bool ShouldVirtualize()
    {
        if (Virtualize.HasValue)
            return Virtualize.Value;
        var source = Items ?? TreeItems;
        if (source is null)
            return false;
        var count = source.TryGetNonEnumeratedCount(out var c) ? c : source.Take(LazyLoadThreshold + 1).Count();
        return count > LazyLoadThreshold;
    }

    void OnOptionsSearch(OptionsSearchEventArgs<TItem> e)
    {
        if (Filter.HasDelegate)
            Filter.InvokeAsync(e);
        else if (DisplayMember is not null)
        {
            var txt = e.Text.Remove(" ");
            e.Items = Items?.Where(w => DisplayMember.Invoke(w)?.Remove(" ")?.Contains(e.Text, StringComparison.OrdinalIgnoreCase) ?? false);
        }
        else
        {
            var txt = e.Text.Remove(" ");
            e.Items = Items?.Where(w => w?.ToString()?.Remove(" ")?.Contains(e.Text, StringComparison.OrdinalIgnoreCase) ?? false);
        }
        var items = e.Items;
        if (_internalSelectedItem is not null && items is not null)
        {
            items = new List<TItem>() { _internalSelectedItem }.Union(items);
        }
        e.Items = items;
    }

    private async Task TreeCallback(DialogResult result)
    {
        if (result.Cancelled)
            return;
        await UpdateSelectedItemAsync(result.Data as TItem);
    }

    // Called by the Autocomplete set binding
    private Task SetSelectedItem(TItem? item) =>
        UpdateSelectedItemAsync(item);

    // Centralized updater: notify parent and update component UI
    private async Task UpdateSelectedItemAsync(TItem? item)
    {
        if (!EqualityComparer<TItem?>.Default.Equals(_internalSelectedItem, item))
        {
            _internalSelectedItem = item;
            EnsureItemIsKnown(item);
            if (SelectedItemChanged.HasDelegate)
            {
                await SelectedItemChanged.InvokeAsync(item);
            }
            await InvokeAsync(StateHasChanged);
        }
    }

    /// <summary>
    /// FluentAutocomplete (via ListComponentBase's parameter processing) resets SelectedOption
    /// back to null - and fires SelectedOptionChanged(null) right back at us - whenever a newly
    /// pushed SelectedOption isn't found in its own (parameter) Items collection. We never bind
    /// Items on the &lt;FluentAutocomplete&gt; in this component's markup (it's populated purely
    /// from live OnOptionsSearch results), so an item picked from the tree dialog - which never
    /// went through a search - fails that Contains() check and gets silently nulled out the
    /// instant we set it. Patching the item directly into the child's Items list (not via markup,
    /// so our own re-renders never overwrite it) keeps that check happy without requiring a
    /// search to have happened first.
    /// </summary>
    private void EnsureItemIsKnown(TItem? item)
    {
        if (item is null || _autocomplete is null)
            return;
        var current = _autocomplete.Items ?? Enumerable.Empty<TItem>();
        if (!current.Contains(item))
        {
            // BL0005 fires because this is normally a footgun (a parent's next render would
            // silently clobber it back) - deliberately safe here since our own markup never
            // binds Items on <FluentAutocomplete>, so nothing ever writes over this.
#pragma warning disable BL0005
            _autocomplete.Items = current.Append(item).ToList();
#pragma warning restore BL0005
        }
    }

    #endregion

}
