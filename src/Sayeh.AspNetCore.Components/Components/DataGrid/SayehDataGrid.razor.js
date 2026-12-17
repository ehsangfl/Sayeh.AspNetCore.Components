let grids = [];
const minWidth = 100;

// Columns without an explicit Width fall back to the "auto" track sizing function (see
// SayehDataGrid.FinishCollectingColumns), which sizes to the widest content across ALL rows of
// that shared CSS grid column. Locking right before a row enters edit mode - and unlocking again
// once it leaves - freezes every column at its current (pre-edit) pixel width for the duration of
// the edit, so the wider input/select/date-picker control rendered by the editing row can't grow
// or shrink columns for every other row. Saving/restoring whatever was already on the element
// (rather than resetting to a hardcoded value) means an earlier manual column resize survives an
// edit/unedit cycle untouched.
export function lockGridColumnWidths(gridElement) {
    if (!gridElement || !gridElement.classList.contains('grid')) {
        return;
    }
    if (gridElement.dataset.preLockGridTemplateColumns !== undefined) {
        // already locked (e.g. a second row started editing before the first one unlocked)
        return;
    }
    gridElement.dataset.preLockGridTemplateColumns = gridElement.style.gridTemplateColumns || '';
    gridElement.style.gridTemplateColumns = getComputedStyle(gridElement).gridTemplateColumns;
}

export function unlockGridColumnWidths(gridElement) {
    if (!gridElement || !gridElement.classList.contains('grid')) {
        return;
    }
    if (gridElement.dataset.preLockGridTemplateColumns === undefined) {
        return;
    }
    gridElement.style.gridTemplateColumns = gridElement.dataset.preLockGridTemplateColumns;
    delete gridElement.dataset.preLockGridTemplateColumns;
}

function getGridContainer(gridElement) {
    const parent = gridElement?.parentElement;
    return parent && parent.classList.contains('sayeh-data-grid-container') ? parent : null;
}

function findVerticalScrollAncestor(element) {
    for (let e = element; e && e !== document.body && e !== document.documentElement; e = e.parentElement) {
        if (getComputedStyle(e).overflowY !== 'visible') {
            return e;
        }
    }
    return null;
}

// Total width the columns need. In grid display mode the <table> always fills its container and
// the tracks overflow it, so add up the resolved track sizes. In table display mode a real table
// grows past width:100% on its own, so its box width is enough.
function requiredGridWidth(gridElement) {
    if (gridElement.classList.contains('grid')) {
        const style = getComputedStyle(gridElement);
        const tracks = style.gridTemplateColumns.split(' ').map(parseFloat).filter(n => !isNaN(n));
        if (tracks.length > 0) {
            const gap = parseFloat(style.columnGap) || 0;
            return tracks.reduce((sum, w) => sum + w, 0) + gap * (tracks.length - 1);
        }
        return gridElement.scrollWidth;
    }
    return gridElement.offsetWidth;
}

// Auto-detects whether the grid needs its own scrollbars, so callers never have to configure
// anything (see .sayeh-data-grid-container in SayehDataGrid.razor.css):
//  - columns fit: the container stays overflow:visible and the grid scrolls with the page, as it
//    always did, so popups and editor dropdowns are never clipped;
//  - columns wider than the container: the container becomes overflow:auto, with max-height capped
//    to the visible height of the nearest scrolling ancestor (or the window). That keeps both
//    scrollbars on screen, and sticky headers and Virtualize keep a bounded scroll viewport.
// A virtualized grid stays in scroll mode once it has entered it: Virtualize may already be using
// the container as its scroll root, and an unbounded root would make it render every item.
function watchGridOverflow(gridElement) {
    const container = getGridContainer(gridElement);
    if (!container) {
        return null;
    }
    const isVirtualized = container.hasAttribute('data-virtualize');
    let frame = 0;
    let scrollAncestor = null;

    const update = () => {
        frame = 0;
        if (!gridElement.isConnected) {
            return;
        }
        // keep watching the header cells: a column resize changes the tracks, not the table box
        gridElement.querySelectorAll('thead th').forEach(th => resizeObserver.observe(th));

        const scrolling = container.classList.contains('sayeh-scroll');
        const overflows = requiredGridWidth(gridElement) > container.clientWidth + 1;
        const shouldScroll = overflows || (scrolling && isVirtualized);

        if (shouldScroll) {
            const ancestor = findVerticalScrollAncestor(container.parentElement);
            if (ancestor !== scrollAncestor) {
                if (scrollAncestor) {
                    resizeObserver.unobserve(scrollAncestor);
                }
                scrollAncestor = ancestor;
                if (scrollAncestor) {
                    resizeObserver.observe(scrollAncestor);
                }
            }
            const available = Math.min(scrollAncestor?.clientHeight || Infinity, window.innerHeight);
            // set the cap before switching overflow on, so the container is never an unbounded scroller
            container.style.maxHeight = `${Math.max(available, 100)}px`;
            container.classList.add('sayeh-scroll');
        } else if (scrolling) {
            container.classList.remove('sayeh-scroll');
            container.style.maxHeight = '';
        }
    };
    const schedule = () => {
        if (!frame) {
            frame = requestAnimationFrame(update);
        }
    };

    const resizeObserver = new ResizeObserver(schedule);
    resizeObserver.observe(container);
    resizeObserver.observe(gridElement);
    // inline grid-template-columns changes (column resize, edit-mode lock) and rows/columns being
    // added or removed can change the required width without resizing any observed box
    const mutationObserver = new MutationObserver(schedule);
    mutationObserver.observe(gridElement, { attributes: true, attributeFilter: ['style'] });
    mutationObserver.observe(gridElement, { childList: true, subtree: true });
    window.addEventListener('resize', schedule);
    update();

    return {
        stop: () => {
            if (frame) {
                cancelAnimationFrame(frame);
            }
            resizeObserver.disconnect();
            mutationObserver.disconnect();
            window.removeEventListener('resize', schedule);
        }
    };
}

export function init(gridElement, autoFocus) {
    if (gridElement === undefined || gridElement === null) {
        return;
    };

    enableColumnResizing(gridElement);
    const overflowWatcher = watchGridOverflow(gridElement);

    let start = gridElement.querySelector('td:first-child');
    let currentRow;

    if (autoFocus) {
        start.focus();
    }

    const bodyClickHandler = event => {
        const columnOptionsElement = gridElement?.querySelector('.col-options');
        if (columnOptionsElement && event.composedPath().indexOf(columnOptionsElement) < 0) {
            gridElement.dispatchEvent(new CustomEvent('closecolumnoptions', { bubbles: true }));
        }
        const columnResizeElement = gridElement?.querySelector('.col-resize');
        if (columnResizeElement && event.composedPath().indexOf(columnResizeElement) < 0) {
            gridElement.dispatchEvent(new CustomEvent('closecolumnresize', { bubbles: true }));
        }
    };
    const keyboardNavigation = (sibling) => {
        if (sibling !== null) {
            if (currentRow) {
                currentRow.classList.remove("active");
                currentRow.dispatchEvent(new CustomEvent("focus"), { Rowid: currentRow.dataset.row_Id });
            }
            currentRow = sibling.closest("tr");
            if (currentRow) {
                currentRow.classList.add("active");
                currentRow.dispatchEvent(new CustomEvent("focus"), { Rowid: currentRow.dataset.row_Id });
            }

            start.closest("tr");
            start.focus();
            sibling.focus();
            start = sibling;
        }
    }
    const keyDownHandler = event => {
        if (document.activeElement.tagName.toLowerCase() != 'table' && document.activeElement.tagName.toLowerCase() != 'td' && document.activeElement.tagName.toLowerCase() != 'th') {
            return;
        }
        const columnOptionsElement = gridElement?.querySelector('.col-options');
        if (columnOptionsElement) {
            if (event.key === "Escape") {
                gridElement.dispatchEvent(new CustomEvent('closecolumnoptions', { bubbles: true }));
                gridElement.focus();
            }
            columnOptionsElement.addEventListener(
                "keydown",
                (event) => {
                    if (event.key === "ArrowRight" || event.key === "ArrowLeft" || event.key === "ArrowDown" || event.key === "ArrowUp") {
                        event.stopPropagation();
                    }
                }
            );
        }
        const columnResizeElement = gridElement?.querySelector('.col-resize');
        if (columnResizeElement) {
            if (event.key === "Escape") {
                gridElement.dispatchEvent(new CustomEvent('closecolumnresize', { bubbles: true }));
                gridElement.focus();
            }
            columnResizeElement.addEventListener(
                "keydown",
                (event) => {
                    if (event.key === "ArrowRight" || event.key === "ArrowLeft" || event.key === "ArrowDown" || event.key === "ArrowUp") {
                        event.stopPropagation();
                    }
                }
            );
        }

        // check if start is a child of gridElement
        if (start !== null && (gridElement.contains(start) || gridElement === start) && document.activeElement === start && document.activeElement.tagName.toLowerCase() !== 'fluent-text-field' && document.activeElement.tagName.toLowerCase() !== 'fluent-menu-item') {
            const idx = start.cellIndex;

            if (event.key === "ArrowUp") {
                // up arrow
                const previousRow = start.parentElement.previousElementSibling;
                if (previousRow !== null) {
                    event.preventDefault();
                    const previousSibling = previousRow.cells[idx];
                    keyboardNavigation(previousSibling);
                }
            } else if (event.key === "ArrowDown") {
                // down arrow
                const nextRow = start.parentElement.nextElementSibling;
                if (nextRow !== null) {
                    event.preventDefault();
                    const nextSibling = nextRow.cells[idx];
                    keyboardNavigation(nextSibling);
                }
            } else if (event.key === "ArrowLeft") {
                // left arrow
                event.preventDefault();
                const previousSibling = (document.body.dir === '' || document.body.dir === 'ltr') ? start.previousElementSibling : start.nextElementSibling;
                keyboardNavigation(previousSibling);
                event.stopPropagation();
            } else if (event.key === "ArrowRight") {
                // right arrow
                event.preventDefault();
                const nextsibling = (document.body.dir === '' || document.body.dir === 'ltr') ? start.nextElementSibling : start.previousElementSibling;
                keyboardNavigation(nextsibling);
                event.stopPropagation();
            }
        }
        else {
            start = document.activeElement;
        }

    };

    const cells = gridElement.querySelectorAll('[role="gridcell"]');
    cells.forEach((cell) => {
        cell.columnDefinition = {
            columnDataKey: "",
            cellInternalFocusQueue: true,
            cellFocusTargetCallback: (cell) => {
                return cell.children[0];
            }
        }
        cell.addEventListener(
            "keydown",
            (event) => {
                if (event.target.role !== "gridcell" && (event.key === "ArrowRight" || event.key === "ArrowLeft")) {
                    event.stopPropagation();
                }
            }
        );
    });

    document.body.addEventListener('click', bodyClickHandler);
    document.body.addEventListener('mousedown', bodyClickHandler); // Otherwise it seems strange that it doesn't go away until you release the mouse button
    gridElement.addEventListener('keydown', keyDownHandler);

    return {
        stop: () => {
            document.body.removeEventListener('click', bodyClickHandler);
            document.body.removeEventListener('mousedown', bodyClickHandler);
            gridElement.removeEventListener('keydown', keyDownHandler);
            overflowWatcher?.stop();
            delete grids[gridElement];
        }
    };
}

export function checkColumnPopupPosition(gridElement, selector) {
    const colPopup = gridElement.querySelector(selector);
    if (colPopup) {
        // keep the popup inside the visible part of the grid: when the grid scrolls horizontally
        // the table itself is wider than what is on screen
        const gridRect = (getGridContainer(gridElement) ?? gridElement).getBoundingClientRect();
        const popupRect = colPopup.getBoundingClientRect();
        const leftOverhang = Math.max(0, gridRect.left - popupRect.left);
        const rightOverhang = Math.max(0, popupRect.right - gridRect.right);
        if (leftOverhang || rightOverhang) {
            const applyOffset = leftOverhang && rightOverhang ? (leftOverhang - rightOverhang) / 2 : (leftOverhang - rightOverhang);
            colPopup.style.transform = `translateX(${applyOffset}px)`;
        }

        colPopup.style.visibility = 'visible';
        colPopup.scrollIntoViewIfNeeded();

        const autoFocusElem = colPopup.querySelector('[autofocus]');
        if (autoFocusElem) {
            autoFocusElem.focus();
        }
    }
}

export function enableColumnResizing(gridElement, resizeColumnOnAllRows = true) {
    const columns = [];
    const headers = gridElement.querySelectorAll('.column-header.resizable');
    const hasHeaderRow = gridElement.querySelectorAll('.column-header.row-header')[0] != null;

    if (headers.length === 0) {
        return;
    }

    const isRTL = getComputedStyle(gridElement).direction === 'rtl';
    const isGrid = gridElement.classList.contains('grid')

    let tableHeight = gridElement.offsetHeight;
    // rows have not been loaded yet, so we need to calculate the height
    if (tableHeight < 70) {
        // by getting the aria rowcount attribute
        const rowCount = gridElement.getAttribute('aria-rowcount');
        if (rowCount) {
            const rowHeight = gridElement.querySelector('thead tr th').offsetHeight;
            // and multiply by the itemsize (== height of the header cells)
            tableHeight = rowCount * rowHeight;
        }
    }

    // Determine the height based on the resizeColumnOnAllRows parameter
    let resizeHandleHeight = tableHeight;
    if (!resizeColumnOnAllRows) {
        // Only use the header height when resizeColumnOnAllRows is false
        // Use the first header's height if available
        resizeHandleHeight = headers.length > 0 ? (headers[0].offsetHeight - 14) : 30; // fallback to 30px if no headers
    }

    headers.forEach((header) => {
        columns.push({
            header,
            size: `${header.clientWidth}px`,
        });

        // remove any previously created divs
        const resizedivs = header.querySelectorAll(".actual-resize-handle");
        resizedivs.forEach(div => div.remove());

        // add a new resize div
        const div = createDiv(resizeHandleHeight, isRTL);
        header.appendChild(div);
        header.style.position = 'relative';
        setListeners(div, isRTL, hasHeaderRow);
    });

    let initialWidths;
    if (gridElement.style.gridTemplateColumns) {
        initialWidths = gridElement.style.gridTemplateColumns;
    } else {
        initialWidths = columns.map(({ size }) => size).join(' ');

        if (isGrid) {
            gridElement.style.gridTemplateColumns = initialWidths;
        }
    }

    const id = gridElement.id;
    if (!grids.find(grid => grid.id === id)) {
        grids.push({
            id,
            columns,
            initialWidths
        });
    }

    function setListeners(div, isRTL,hasHeaderRow) {
        let pageX, curCol, curColWidth;

        div.addEventListener('pointerdown', function (e) {
            curCol = e.target.parentElement;
            pageX = e.pageX;

            const padding = paddingDiff(curCol);

            curColWidth = curCol.offsetWidth - padding;
        });

        div.addEventListener('pointerover', function (e) {
            e.target.style.borderInlineEnd = 'var(--fluent-data-grid-resize-handle-width) solid var(--fluent-data-grid-resize-handle-color)';
            e.target.previousElementSibling.style.visibility = 'hidden';
        });

        div.addEventListener('pointerup', removeBorder);
        div.addEventListener('pointercancel', removeBorder);
        div.addEventListener('pointerleave', removeBorder);

        document.addEventListener('pointermove', (e) =>
            requestAnimationFrame(() => {
                gridElement.style.tableLayout = 'fixed';

                if (curCol) {
                    const rawDiffX = e.pageX - pageX;
                    const diffX = isRTL ? -rawDiffX : rawDiffX;
                    const column = columns.find(({ header }) => header === curCol);

                    column.size = parseInt(Math.max(parseInt(column.header.style.minWidth), curColWidth + diffX), 10) + 'px';

                    columns.forEach((col) => {
                        if (col.size.startsWith('minmax')) {
                            col.size = parseInt(col.header.clientWidth, 10) + 'px';
                        }
                    });

                    const templatePrefix = hasHeaderRow ? "1.5rem " : "";
                    if (isGrid) {
                        gridElement.style.gridTemplateColumns = templatePrefix + columns
                            .map(({ size }) => size)
                            .join(' ');
                    }
                    else {
                        curCol.style.width = column.size;
                    }
                }
            })
        );

        document.addEventListener('pointerup', function () {
            curCol = undefined;
            curColWidth = undefined;
            pageX = undefined;
        });
    }

    function createDiv(height, isRTL) {
        const div = document.createElement('div');
        div.className = "actual-resize-handle";
        div.style.top = '5px';
        div.style.position = 'absolute';
        div.style.cursor = 'col-resize';
        div.style.userSelect = 'none';
        div.style.height = (height - 5) + 'px';
        div.style.width = '6px';
        div.style.opacity = 'var(--fluent-data-grid-header-opacity)'

        if (isRTL) {
            div.style.left = '0';
            div.style.right = 'unset';
        } else {
            div.style.left = 'unset';
            div.style.right = '0';
        }
        return div;
    }

    function paddingDiff(col) {
        if (getStyleVal(col, 'box-sizing') === 'border-box') {
            return 0;
        }

        const padLeft = getStyleVal(col, 'padding-left');
        const padRight = getStyleVal(col, 'padding-right');
        return parseInt(padLeft) + parseInt(padRight);
    }

    function getStyleVal(elm, css) {
        return window.getComputedStyle(elm, null).getPropertyValue(css);
    }

    function removeBorder(e) {
        e.target.style.borderInlineEnd = '';
        e.target.previousElementSibling.style.visibility = 'visible';
    }
}



export function resetColumnWidths(gridElement) {
    const isGrid = gridElement.classList.contains('grid');
    const grid = grids.find(({ id }) => id === gridElement.id);
    if (!grid) {
        return;
    }

    const columnsWidths = grid.initialWidths.split(' ');

    grid.columns.forEach((column, index) => {
        if (isGrid) {
            column.size = columnsWidths[index];
        } else {
            column.header.style.width = columnsWidths[index];
        }
    });

    if (isGrid) {
        gridElement.style.gridTemplateColumns = grid.initialWidths;
    }
    gridElement.dispatchEvent(
        new CustomEvent('closecolumnresize', { bubbles: true })
    );
    gridElement.focus();
}

export function resizeColumnDiscrete(gridElement, column, change) {
    const isGrid = gridElement.classList.contains('grid');
    const columns = [];
    let headerBeingResized;

    if (!column) {
        const targetElement = document.activeElement.parentElement.parentElement.parentElement.parentElement;
        if (!(targetElement.classList.contains("column-header") && targetElement.classList.contains("resizable"))) {
            return;
        }
        headerBeingResized = targetElement;
    }
    else {
        headerBeingResized = gridElement.querySelector('.column-header[col-index="' + column + '"]');
    }


    grids.find(({ id }) => id === gridElement.id).columns.forEach(column => {
        if (column.header === headerBeingResized) {
            const width = headerBeingResized.offsetWidth + change;

            if (change < 0) {
                Math.max(parseInt(column.header.style.minWidth), width) + 'px';
            }
            else {
                column.size = width + 'px';
            }
            column.header.style.width = column.size;
        }
        if (isGrid) {
            if (column.size.startsWith('minmax')) {
                column.size = parseInt(column.header.clientWidth, 10) + 'px';
            }
        }
        columns.push(column.size);
    });
    if (isGrid) {
        gridElement.style.gridTemplateColumns = columns.join(' ');
    }
}

export function resizeColumnExact(gridElement, column, width) {
    const isGrid = gridElement.classList.contains('grid');
    const columns = [];
    let headerBeingResized = gridElement.querySelector('.column-header[col-index="' + column + '"]');

    if (!headerBeingResized) {
        return;
    }

    grids.find(({ id }) => id === gridElement.id).columns.forEach(column => {
        if (column.header === headerBeingResized) {
            Math.max(parseInt(column.header.style.minWidth), width) + 'px';
            column.header.style.width = column.size;
        }
        if (isGrid) {
            if (column.size.startsWith('minmax')) {
                column.size = parseInt(column.header.clientWidth, 10) + 'px';
            }
            column.header.style.width = column.size;
            columns.push(column.size);
        }
    });

    if (isGrid) {
        gridElement.style.gridTemplateColumns = columns.join(' ');
    }

    gridElement.dispatchEvent(new CustomEvent('closecolumnresize', { bubbles: true }));
    gridElement.focus();
}

export function autoFitGridColumns(gridElement, columnCount) {
    let gridTemplateColumns = '';

    for (var i = 0; i < columnCount; i++) {
        const columnWidths = Array
            .from(gridElement.querySelectorAll(`[col-index="${i + 1}"]`))
            .flatMap((x) => x.offsetWidth);

        const maxColumnWidth = Math.max(...columnWidths);

        gridTemplateColumns += ` ${maxColumnWidth}px`;
    }

    gridElement.style.gridTemplateColumns = gridTemplateColumns;
    gridElement.classList.remove("auto-fit");

    grids[gridElement.id] = gridTemplateColumns;
}

function calculateVisibleRows(gridElement, rowHeight) {
    if (rowHeight <= 0) {
        return 0;
    }

    const gridContainer = (getGridContainer(gridElement) ?? gridElement).parentElement;

    if (!gridContainer) {
        return 0;
    }

    const availableHeight = gridContainer?.clientHeight || window.visualViewport?.height || window.innerHeight;

    const visibleRows = Math.max(Math.floor(availableHeight / rowHeight), 1);
    return visibleRows;
}

export function dynamicItemsPerPage(gridElement, dotNetObject, rowSize) {
    const observer = new ResizeObserver(() => {
        const visibleRows = calculateVisibleRows(gridElement, rowSize)
        dotNetObject.invokeMethodAsync('UpdateItemsPerPageAsync', visibleRows)
            .catch(err => console.error("Error invoking Blazor method:", err));
    });

    const targetElement = (getGridContainer(gridElement) ?? gridElement).parentElement;
    if (targetElement) {
        observer.observe(targetElement);
    }
}
