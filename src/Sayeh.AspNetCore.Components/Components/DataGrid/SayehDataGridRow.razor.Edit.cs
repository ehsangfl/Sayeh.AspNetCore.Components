using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components.Forms;
using Sayeh.AspNetCore.Components.DataGrid.Infrastructure;

namespace Sayeh.AspNetCore.Components
{
    partial class SayehDataGridRow<TItem>
    {

        #region Fields

        Nullable<bool> _implementedIEditableObject;
        List<ValidationResult>? _validationResult;
        ValidationContext? _validationContext;
        SayehDataGridCell<TItem>? _currentEditCell;
        private bool _pendingColumnWidthsUnlock;

        internal DataGridItemMode Mode { get; set; } = DataGridItemMode.Readonly;


        #endregion

        #region Parameters

        private EditContext _editContext;

        #endregion

        #region Functions

        [RequiresUnreferencedCode("Use 'MethodFriendlyToTrimming' instead", Url = "http://help/unreferencedcode")]
        internal async Task<bool> BeginEditAsync()
        {
            if (!_implementedIEditableObject.HasValue)
                _implementedIEditableObject = typeof(IEditableObject).IsAssignableFrom(typeof(TItem));
            if (Columns is null || Item is null)
                return false;
            if (Mode == DataGridItemMode.Readonly && GridContext.Grid.BeginItemEdit(this))
            {
                // Lock the grid's current column widths before this row's cells render their (often
                // wider) edit controls, so entering edit mode can't reflow every other row's columns.
                await Grid.LockColumnWidthsAsync();
                _validationContext = new ValidationContext(Item);
                _validationResult = new List<ValidationResult>();
                _editContext = new EditContext(Item);
                Mode = DataGridItemMode.Edit;
                foreach (var col in Columns.Where(w => w.IsEditable))
                    ColBeginEdit(col);
                StateHasChanged();
                Columns.First().SetFocuse();
                //Grid.setCellEditableConfig(this);
            }
            else
                return false;
            return true;
        }

        internal void EndEdit()
        {
            if (_implementedIEditableObject!.Value)
                ((IEditableObject)Item!).EndEdit();
            Mode = DataGridItemMode.Readonly;
            foreach (var cell in cells.Where(w => w.Value.Column?.IsEditable ?? false))
                cell.Value.MakeValid();
            _currentEditCell = null;
            // Unlock only once this row has actually re-rendered back to readonly content -
            // see OnAfterRenderAsync - otherwise the column widths would be recalculated against
            // the still-showing (wider) edit controls.
            _pendingColumnWidthsUnlock = true;
            StateHasChanged();
            //Grid.removeCellEditableConfig(this);
        }

        [RequiresUnreferencedCode("Use 'MethodFriendlyToTrimming' instead", Url = "http://help/unreferencedcode")]
        internal async Task<bool> CanCommit()
        {
            if (Columns is null || Item is null)
                return true;
            if (Mode == DataGridItemMode.Readonly)
                return false;
            _validationResult?.Clear();
            foreach (var cell in cells.Where(w => w.Value.Column?.IsEditable ?? false))
            {
                cell.Value.MakeValid();
            }
            await Task.Delay(10);
            if (!CommitCell())
                return false;
            CommitEdit();
            _validationContext!.MemberName = null;
            // All the attributes, not only [Required] (e.g. GuidRequired on a combobox's foreign key)
            var isValid = Validator.TryValidateObject(Item!, _validationContext!, _validationResult!, validateAllProperties: true);
            if (!isValid)
                ShowErrors();
            return isValid;
        }

        /// <summary>
        /// Shows each validation error on the cell of its property; errors of a property without an editable column
        /// (or of the whole item) on the first editable cell, so the row never refuses to commit without saying why.
        /// </summary>
        private void ShowErrors()
        {
            var editableCells = cells.Values.Where(w => w.Column?.IsEditable ?? false).OrderBy(o => o.ColumnIndex).ToList();
            var paths = editableCells.Select(s => ((IEditableColumn<TItem>)s.Column!).GetEditPropertyPath()).ToList();
            var unmatched = _validationResult!.Where(w => !w.MemberNames.Any(a => paths.Contains(a))).Select(s => s.ErrorMessage).ToList();
            for (var i = 0; i < editableCells.Count; i++)
            {
                var errorMessages = _validationResult!.Where(a => a.MemberNames.Any(a => a == paths[i])).Select(s => s.ErrorMessage);
                if (i == 0)
                    errorMessages = errorMessages.Concat(unmatched);
                var error = string.Join("<br>", errorMessages.Distinct());
                if (!string.IsNullOrEmpty(error))
                    editableCells[i].MakeInvalid(error);
            }
        }

        private bool CommitCell()
        {
            if (_currentEditCell is null)
                return true;
            var col = _currentEditCell.Column;
            if (col is null)
                return false;
            if (!col.IsEditable)
                return true;
            var cprvcol = ((IEditableColumn<TItem>)col);
            if (cprvcol is not null)
            {
                _validationContext!.MemberName = cprvcol.GetEditPropertyPath();
                if (string.IsNullOrEmpty(_validationContext!.MemberName))
                    return true;
                //if property does not have valide data or event has Cancel == true, prevent cell change and set focuse to previouse cell
                if (!Validator.TryValidateProperty(ValueToValidate(cprvcol.GetCurrentValue(), _validationContext.MemberName), _validationContext, _validationResult)
                    || !Grid.EditEndingForCell(Item!, cprvcol.GetEditPropertyPath(), cprvcol.GetCurrentValue(), EditActionEnum.Commit))
                {
                    var error = string.Join("<br>", _validationResult!.Where(w => w.MemberNames.Contains(_validationContext.MemberName)).Select(s => s.ErrorMessage).Distinct());
                    if (!string.IsNullOrEmpty(error))
                        _currentEditCell.MakeInvalid(error);
                    col.SetFocuse();
                    return false;
                }
                else
                {
                    cprvcol.UpdateSource();
                    Grid.EditEndedForCell(Item!, cprvcol.GetEditPropertyPath(), EditActionEnum.Commit);
                }

            }
            return true;
        }

        /// <summary>
        /// An empty editor (e.g. a combobox with nothing picked) gives null, which is stored as the default of a
        /// non-nullable property; validate that, since <see cref="Validator"/> throws on null for a value type.
        /// </summary>
        private static object? ValueToValidate(object? value, string propertyName)
        {
            if (value is not null)
                return value;
            var type = typeof(TItem).GetProperty(propertyName)?.PropertyType;
            return type is { IsValueType: true } && Nullable.GetUnderlyingType(type) is null ? Activator.CreateInstance(type) : null;
        }

        private void ColBeginEdit(SayehColumnBase<TItem> col)
        {
            if (!col.IsEditable)
                return;
            var cCol = ((IEditableColumn<TItem>)col);
            if (cCol is null)
                return;
            cCol.BeginEdit(Item!);
            if (!cCol.IsReadonly)
                col.InternalIsReadonly = !Grid.BeginPropertyEdit(Item!, cCol.GetEditPropertyPath());
            else
                col.InternalIsReadonly = true;
        }

        private void CommitEdit()
        {
            if (Columns is null)
                return;
            foreach (var col in Columns.Where(w => w.IsEditable).Cast<IEditableColumn<TItem>>())
            {
                col.UpdateSource();
            }
            StateHasChanged();
        }

        internal async void CancelEdit()
        {
            if (_implementedIEditableObject!.Value)
                ((IEditableObject)Item!).CancelEdit();
            if (_currentEditCell is not null)
            {
                var col = Columns!.ElementAt(_currentEditCell.ColumnIndex - 1);
                if (col.IsEditable)
                {
                    var cCol = ((IEditableColumn<TItem>)col);
                    Grid.EditEndedForCell(Item!, cCol.GetEditPropertyPath(), EditActionEnum.Cancel);
                }
                _currentEditCell = null;
            }
            if (Mode == DataGridItemMode.Edit)
                Mode = DataGridItemMode.Readonly;
            await Grid.EndEdit(this, EditActionEnum.Cancel);
            //Grid.removeCellEditableConfig(this);
            _pendingColumnWidthsUnlock = true;
            StateHasChanged();
        }

        [RequiresUnreferencedCode("Use 'MethodFriendlyToTrimming' instead", Url = "http://help/unreferencedcode")]
        private async Task OnRowDblClickedAsync()
        {
            if (Grid.IsReadonly && RowType == Microsoft.FluentUI.AspNetCore.Components.DataGridRowType.Default)
                return;
            await BeginEditAsync();
        }

        #endregion

    }
}
