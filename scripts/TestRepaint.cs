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
        return 0;
    }
}
