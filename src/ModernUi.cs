using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RemoteWorkCheck {
public static class UiTheme {
    public static readonly Color Canvas=Color.FromArgb(244,246,250),Ink=Color.FromArgb(24,39,62),Muted=Color.FromArgb(101,114,135),Blue=Color.FromArgb(43,94,222),Border=Color.FromArgb(225,231,240);
    public static GraphicsPath Rounded(RectangleF r,float radius) {
        float d=radius*2;var path=new GraphicsPath();path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
    }
    public static Color StateColor(State state){return state==State.Pass?Color.FromArgb(18,119,82):state==State.Fail?Color.FromArgb(180,49,49):Color.FromArgb(148,99,21);}
    public static Color StateBackground(State state){return state==State.Pass?Color.FromArgb(231,246,238):state==State.Fail?Color.FromArgb(253,235,235):Color.FromArgb(255,245,222);}
}
public class UiCard : Panel {
    // Rounded edges depend on the entire client size. Invalidating only the newly
    // exposed strip preserves old right/bottom borders inside the resized card.
    public UiCard(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);BackColor=Color.White;Padding=new Padding(18);}
    protected override void OnPaintBackground(PaintEventArgs e){using(var brush=new SolidBrush(Parent==null?UiTheme.Canvas:Parent.BackColor))e.Graphics.FillRectangle(brush,ClientRectangle);}
    protected override void OnPaint(PaintEventArgs e){e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var path=UiTheme.Rounded(new RectangleF(0.5f,0.5f,Width-1,Height-1),12))using(var brush=new SolidBrush(BackColor))using(var pen=new Pen(UiTheme.Border)){e.Graphics.FillPath(brush,path);e.Graphics.DrawPath(pen,path);}base.OnPaint(e);}
}
public class UiButton : Button {
    bool hovered;
    public UiButton(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;}
    protected override void OnMouseEnter(EventArgs e){hovered=true;Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){hovered=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnPaint(PaintEventArgs e){
        using(var brush=new SolidBrush(Parent==null?UiTheme.Canvas:Parent.BackColor))e.Graphics.FillRectangle(brush,ClientRectangle);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        Color background=!Enabled?Color.FromArgb(227,232,241):hovered?Color.FromArgb(34,78,194):UiTheme.Blue;
        using(var path=UiTheme.Rounded(new RectangleF(0,0,Width-1,Height-1),9))using(var brush=new SolidBrush(background))e.Graphics.FillPath(brush,path);
        TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Enabled?Color.White:UiTheme.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,new Rectangle(5,5,Width-10,Height-10),Color.White,background);
    }
}
public sealed class ResultDetailsForm : Form {
    public ResultDetailsForm(Result result){
        Text="Пояснение — "+result.Name;Icon=Branding.AppIcon();Font=new Font("Segoe UI",10);BackColor=UiTheme.Canvas;ForeColor=UiTheme.Ink;StartPosition=FormStartPosition.CenterParent;
        Size=new Size(650,490);MinimumSize=new Size(540,400);ShowInTaskbar=false;MinimizeBox=false;MaximizeBox=false;
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(24),ColumnCount=1,RowCount=4};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,56));Controls.Add(layout);
        layout.Controls.Add(new Label {Text=result.Name,Font=new Font("Segoe UI",19,FontStyle.Bold),Dock=DockStyle.Fill,Margin=new Padding(0)},0,0);
        layout.Controls.Add(new Label {Text=result.Label,ForeColor=UiTheme.StateColor(result.State),Font=new Font("Segoe UI",11,FontStyle.Bold),Dock=DockStyle.Fill,Margin=new Padding(0)},0,1);
        var card=new UiCard {Dock=DockStyle.Fill,Margin=new Padding(0,8,0,8),Padding=new Padding(20)};
        var content=new TextBox {Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BackColor=Color.White,ForeColor=UiTheme.Ink,TabStop=false,
            Text="Результат\r\n"+result.Value+"\r\n\r\nТребование\r\n"+result.Rule+"\r\n\r\nПояснение\r\n"+result.Detail};
        card.Controls.Add(content);layout.Controls.Add(card,0,2);
        var close=new UiButton {Text="Понятно",Size=new Size(160,42),Anchor=AnchorStyles.Right,DialogResult=DialogResult.OK,Margin=new Padding(0,8,0,0)};layout.Controls.Add(close,0,3);AcceptButton=close;CancelButton=close;
    }
}
}
