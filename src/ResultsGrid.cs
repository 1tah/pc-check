using System.Windows.Forms;

namespace RemoteWorkCheck {
// Keep mouse clicks and tooltips, but never create a current/selected cell or header.
public class ResultsGrid : DataGridView {
    public ResultsGrid() {
        ReadOnly=true;TabStop=false;MultiSelect=false;ClipboardCopyMode=DataGridViewClipboardCopyMode.Disable;
    }
    protected override void SetSelectedCellCore(int columnIndex,int rowIndex,bool selected) {if(!selected)base.SetSelectedCellCore(columnIndex,rowIndex,false);}
    protected override void SetSelectedRowCore(int rowIndex,bool selected) {if(!selected)base.SetSelectedRowCore(rowIndex,false);}
    protected override void SetSelectedColumnCore(int columnIndex,bool selected) {if(!selected)base.SetSelectedColumnCore(columnIndex,false);}
    protected override bool SetCurrentCellAddressCore(int columnIndex,int rowIndex,bool setAnchorCellAddress,bool validateCurrentCell,bool throughMouseClick) {
        if(columnIndex>=0 && rowIndex>=0)return false;
        return base.SetCurrentCellAddressCore(columnIndex,rowIndex,setAnchorCellAddress,validateCurrentCell,throughMouseClick);
    }
}
}
