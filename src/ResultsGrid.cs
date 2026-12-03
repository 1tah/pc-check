using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteWorkCheck {
// Keep mouse clicks and tooltips, but never create a current/selected cell or header.
public class ResultsGrid : DataGridView {
    public event EventHandler<RowInvokedEventArgs> RowInvoked;
    public ResultsGrid() {
        ReadOnly=true;TabStop=false;MultiSelect=false;ClipboardCopyMode=DataGridViewClipboardCopyMode.Disable;
    }
    internal void FitRows(){AutoResizeRows(DataGridViewAutoSizeRowsMode.AllCells,true);}
    internal void FitRow(int index){AutoResizeRow(index,DataGridViewAutoSizeRowMode.AllCells,true);}
    protected override void SetSelectedCellCore(int columnIndex,int rowIndex,bool selected) {if(!selected)base.SetSelectedCellCore(columnIndex,rowIndex,false);}
    protected override void SetSelectedRowCore(int rowIndex,bool selected) {if(!selected)base.SetSelectedRowCore(rowIndex,false);}
    protected override void SetSelectedColumnCore(int columnIndex,bool selected) {if(!selected)base.SetSelectedColumnCore(columnIndex,false);}
    protected override bool SetCurrentCellAddressCore(int columnIndex,int rowIndex,bool setAnchorCellAddress,bool validateCurrentCell,bool throughMouseClick) {
        if(columnIndex>=0 && rowIndex>=0)return false;
        return base.SetCurrentCellAddressCore(columnIndex,rowIndex,setAnchorCellAddress,validateCurrentCell,throughMouseClick);
    }
    internal void ExplainAt(Point location) {
        var hit=HitTest(location.X,location.Y);
        if(hit.Type==DataGridViewHitTestType.Cell && hit.RowIndex>=0 && hit.RowIndex<Rows.Count && !Rows[hit.RowIndex].IsNewRow) {
            var handler=RowInvoked;if(handler!=null)handler(this,new RowInvokedEventArgs(hit.RowIndex));
        }
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        // CellClick is suppressed when changing CurrentCell is denied; mouse hit testing is independent.
        if(e.Button==MouseButtons.Left)ExplainAt(e.Location);
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);var hit=HitTest(e.X,e.Y);Cursor=hit.Type==DataGridViewHitTestType.Cell && hit.RowIndex>=0?Cursors.Hand:Cursors.Default;
    }
}
public sealed class RowInvokedEventArgs : EventArgs {
    public int RowIndex {get;private set;}
    public RowInvokedEventArgs(int rowIndex){RowIndex=rowIndex;}
}
}
