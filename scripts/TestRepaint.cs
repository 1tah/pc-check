using System;
using System.Drawing;
using System.Windows.Forms;
using RemoteWorkCheck;

sealed class CardProbe : UiCard {
    public void PaintInto(Bitmap bitmap,Rectangle clip) {
        using(var graphics=Graphics.FromImage(bitmap)) {
            graphics.SetClip(clip);
            var args=new PaintEventArgs(graphics,clip);
            base.OnPaintBackground(args);base.OnPaint(args);
        }
    }
}
sealed class ResizeProbe : MainForm {
    public void BeginDrag(){base.OnResizeBegin(EventArgs.Empty);}
    public void EndDrag(){base.OnResizeEnd(EventArgs.Empty);}
    public ResultsGrid Grid {get{return FindGrid(this);}}
    static ResultsGrid FindGrid(Control parent){foreach(Control child in parent.Controls){var grid=child as ResultsGrid;if(grid!=null)return grid;grid=FindGrid(child);if(grid!=null)return grid;}return null;}
}
static class TestRepaint {
    [STAThread] static int Main() {
        using(var card=new CardProbe())using(var bitmap=new Bitmap(320,220)) {
            card.Size=new Size(160,100);var handle=card.Handle;
            card.PaintInto(bitmap,card.ClientRectangle);
            Rectangle dirty=Rectangle.Empty;
            card.Invalidated+=(s,e)=>dirty=Rectangle.Union(dirty,e.InvalidRect);
            card.Size=new Size(260,180);
            if(!dirty.Contains(card.ClientRectangle))throw new Exception("Resize must invalidate the entire rounded card.");
            card.PaintInto(bitmap,dirty);
            if(bitmap.GetPixel(159,50).ToArgb()!=Color.White.ToArgb() || bitmap.GetPixel(80,99).ToArgb()!=Color.White.ToArgb())throw new Exception("Old borders remain after incremental resize painting.");
            using(var g=Graphics.FromImage(bitmap))g.Clear(Color.Magenta);
            card.PaintInto(bitmap,new Rectangle(40,40,20,20));
            if(bitmap.GetPixel(10,10).ToArgb()!=Color.Magenta.ToArgb() || bitmap.GetPixel(45,45).ToArgb()!=Color.White.ToArgb())throw new Exception("Partial paint must respect the update clip.");
        }
        Console.WriteLine("PASS Rounded cards erase old borders after resize and respect partial paint clips");
        using(var form=new ResizeProbe()) {
            form.Show();form.Width=1200;Application.DoEvents();var grid=form.Grid;
            if(grid.Columns.Count!=4)throw new Exception("Results must have four columns without a details button.");
            string value="USB audio device USB audio device USB audio device USB audio device USB audio device USB audio device USB audio device USB audio device USB audio device USB audio device USB audio device USB audio device";
            for(int i=0;i<13;i++)grid.Rows.Add("Test "+i,"Pass",value,"Requirement text");
            form.EndDrag();int wideHeight=grid.Rows[0].Height,wideWidth=grid.Columns[2].Width,changes=0;
            grid.RowHeightChanged+=(s,e)=>changes++;
            form.BeginDrag();var watch=System.Diagnostics.Stopwatch.StartNew();
            // A running diagnostic may update a device value during the drag.
            // This also guarantees a needed reflow on small CI desktops where
            // Windows clamps the initial form width to the working area.
            grid[2,0].Value=value+" "+value;
            for(int width=1190;width>=900;width-=10){form.Width=width;form.Refresh();Application.DoEvents();}
            watch.Stop();
            if(changes!=0)throw new Exception("Wrapped row heights were recalculated during live resizing.");
            form.EndDrag();
            Console.WriteLine("Resize metrics: value column "+wideWidth+" -> "+grid.Columns[2].Width+", row "+wideHeight+" -> "+grid.Rows[0].Height+", changes on release "+changes);
            if(grid.Rows[0].Height<=wideHeight || changes==0)throw new Exception("Rows must fit wrapped text after releasing the resize handle.");
            for(int i=0;i<grid.Rows.Count;i++)if(grid.Rows[i].Height<grid.Rows[i].GetPreferredHeight(i,DataGridViewAutoSizeRowMode.AllCells,true))throw new Exception("Wrapped text is clipped after resizing.");
            Console.WriteLine("PASS Filled table keeps row heights while dragging and refits updated text on release (30 resize steps: "+watch.ElapsedMilliseconds+" ms)");
            form.Close();
        }
        return 0;
    }
}
