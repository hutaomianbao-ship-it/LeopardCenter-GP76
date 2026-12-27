using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Leopard;

// A normal WinForms menu keeps built-in keyboard navigation, accessibility and focus handling.
// Only its painting changes. In high contrast mode Windows draws the entire menu.
internal sealed class TrayMenu : ContextMenuStrip
{
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(nint handle,int attr,ref int value,int size);
    private readonly Font labelFont=new("Microsoft YaHei UI",9.5f,FontStyle.Regular);
    private readonly Icon shield;
    private bool light,highContrast;

    internal sealed class Entry(string text,string symbol,EventHandler click,bool on):ToolStripMenuItem(text,null,click)
    {
        public string Symbol=>symbol;
        public bool Current=>on;
        public override Size GetPreferredSize(Size constrainingSize)
        {
            float scale=(Owner?.DeviceDpi??96)/96f;
            int height=(int)Math.Ceiling(scale*35);
            var size=TextRenderer.MeasureText(Text,Font);
            return new(Math.Max(size.Width+(int)(scale*76),(int)(scale*197)),Math.Max(height,size.Height+(int)(scale*10)));
        }
    }

    public TrayMenu(Icon icon)
    {
        shield=icon;
        ShowImageMargin=false;
        Font=labelFont;
        ShowItemToolTips=false;
        ShowCheckMargin=false;
        AutoSize=true;
        DoubleBuffered=true;
    }

    internal void ResetItems(bool lightTheme)
    {
        SuspendLayout();
        while(Items.Count>0)Items[0].Dispose();
        light=lightTheme;highContrast=SystemInformation.HighContrast;
        if(highContrast)
        {
            RenderMode=ToolStripRenderMode.System;
            BackColor=SystemColors.Menu;ForeColor=SystemColors.MenuText;
            ShowCheckMargin=true;
        }
        else
        {
            ShowCheckMargin=false;
            var r=new MenuPainter(light,shield);
            BackColor=r.Background;ForeColor=r.Foreground;
            Renderer=r;
        }
        int pad=(int)Math.Round(DeviceDpi/96d*5);
        Padding=new Padding(1,pad,1,pad);
        MinimumSize=new Size((int)Math.Round(197*DeviceDpi/96d),0);
        if(IsHandleCreated)Frame();
    }
    internal void Item(string text,string symbol,EventHandler handler,bool enabled=true,bool current=false)
    {
        var entry=new Entry(text,symbol,handler,current){Enabled=enabled,Checked=current,AccessibleName=text};
        Items.Add(entry);
    }
    internal void Line()=>Items.Add(new ToolStripSeparator());
    internal void Finish()
    {
        ResumeLayout(true);
        var widest=Items.OfType<Entry>().Select(i=>i.GetPreferredSize(Size.Empty).Width).DefaultIfEmpty().Max();
        MinimumSize=new Size(Math.Max(MinimumSize.Width,widest+Padding.Horizontal),0);
    }

    protected override void OnOpened(EventArgs e)
    {
        Frame();
        base.OnOpened(e);
    }
    private void Frame()
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        int dark=light||highContrast?0:1,round=highContrast?0:2;
        DwmSetWindowAttribute(Handle,20,ref dark,sizeof(int));
        DwmSetWindowAttribute(Handle,33,ref round,sizeof(int));
        int border=highContrast?unchecked((int)0xffffffff):ColorTranslator.ToWin32(light?Color.FromArgb(207,214,227):Color.FromArgb(56,65,85));
        DwmSetWindowAttribute(Handle,34,ref border,sizeof(int));
    }
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if(disposing)labelFont.Dispose();
    }

    private sealed class MenuPainter(bool light,Icon shield):ToolStripRenderer
    {
        public Color Background=>light?Color.White:Color.FromArgb(24,29,41);
        public Color Foreground=>light?Color.FromArgb(26,34,52):Color.FromArgb(239,242,252);
        Color Stroke=>light?Color.FromArgb(94,108,133):Color.FromArgb(171,184,211);
        Color Accent=>light?Color.FromArgb(35,83,203):Color.FromArgb(137,180,255);
        Color Hover=>light?Color.FromArgb(233,240,255):Color.FromArgb(43,56,82);
        Color Divider=>light?Color.FromArgb(223,229,240):Color.FromArgb(52,61,80);
        Color Disabled=>light?Color.FromArgb(115,123,141):Color.FromArgb(133,145,168);

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)=>e.Graphics.Clear(Background);
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen=new Pen(Divider);
            var size=e.ToolStrip.Size;
            e.Graphics.DrawRectangle(pen,0,0,size.Width-1,size.Height-1);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e){}
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int inset=(int)Math.Round(11*(e.Item.Owner?.DeviceDpi??96)/96d);
            using var pen=new Pen(Divider);
            e.Graphics.DrawLine(pen,inset,e.Item.Height/2,e.Item.Width-inset,e.Item.Height/2);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if(e.Item is not Entry item)return;
            var g=e.Graphics;
            float k=(item.Owner?.DeviceDpi??96)/96f;
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(item.Enabled && (item.Selected||item.Pressed))
            {
                using var brush=new SolidBrush(Hover);
                float h=item.Height/k;
                g.FillRoundedRectangle(brush,new RectangleF(4*k,1*k,item.Width-8*k,(h-2)*k),new SizeF(6*k,6*k));
            }
            float side=18*k;
            float top=(item.Height-side)/2;
            var color=item.Current?Accent:!item.Enabled?Disabled:item.Selected?Accent:Stroke;
            if(item.Symbol=="open")g.DrawIcon(shield,new Rectangle((int)(13*k),(int)top,(int)side,(int)side));
            else DrawSymbol(g,item.Symbol,13*k,top,side,color);
            if(item.Current)DrawSymbol(g,"check",item.Width-31*k,top,side,Accent);
            g.Restore(state);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var item=e.Item;int left=(int)Math.Round(42*(item.Owner?.DeviceDpi??96)/96d);
            var box=new Rectangle(left,0,item.Width-left-(int)(32*(item.Owner?.DeviceDpi??96)/96d),item.Height);
            var color=item is Entry {Current:true}?Accent:!item.Enabled?Disabled:Foreground;
            TextRenderer.DrawText(e.Graphics,item.Text,item.Font,box,color,TextFormatFlags.VerticalCenter|
                TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis);
        }

        static void DrawSymbol(Graphics g,string key,float x,float y,float side,Color col)
        {
            var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(side/24,side/24);
            using var p=new Pen(col,1.75f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
            void L(params PointF[] pts)=>g.DrawLines(p,pts);
            switch(key)
            {
                case "connect":
                    L(new(3.5f,5.5f),new(12,2),new(20.5f,5.5f),new(20.5f,11));
                    g.DrawBezier(p,20.5f,11,20.5f,16,17,20,12,22);
                    g.DrawBezier(p,12,22,7,20,3.5f,16,3.5f,11);
                    g.DrawLine(p,3.5f,11,3.5f,5.5f);
                    L(new(8.25f,12),new(11,14.75f),new(16,9.75f));break;
                case "bios":
                    g.DrawRectangle(p,5,5,14,14);g.DrawRectangle(p,9,9,6,6);
                    foreach(int d in new[]{9,15})
                    {
                        g.DrawLine(p,d,2,d,5);g.DrawLine(p,d,19,d,22);
                        g.DrawLine(p,2,d,5,d);g.DrawLine(p,19,d,22,d);
                    }
                    break;
                case "eco":
                    g.DrawBezier(p,6,18,0,11,7,6,12,6);
                    g.DrawBezier(p,12,6,16,6,19,4,20,3);
                    g.DrawBezier(p,20,3,23,13,18,23,6,18);
                    g.DrawBezier(p,3,21,5,16,10,13,14,11);break;
                case "quiet": case "moon":
                    g.DrawBezier(p,10,3,0,5,1,21,12,21);
                    g.DrawBezier(p,12,21,16,21,20,18,21,14);
                    g.DrawBezier(p,21,14,14,17,7,10,10,3);break;
                case "balanced":
                    g.DrawArc(p,2.5f,4,19,19,150,240);
                    g.DrawLine(p,12,13.5f,17,8.5f);
                    g.DrawEllipse(p,10.8f,12.3f,2.4f,2.4f);break;
                case "turbo":
                    L(new(14,2),new(4,14),new(11,14),new(10,22),new(20,10),new(13,10),new(14,2));break;
                case "auto":
                    g.DrawEllipse(p,9,9,6,6);
                    for(int k=0;k<3;k++)
                    {
                        g.DrawBezier(p,9,11,2,9,8,1,15,2.5f);
                        g.DrawBezier(p,15,2.5f,18,3,12,5,13,9);
                        g.TranslateTransform(12,12);g.RotateTransform(120);g.TranslateTransform(-12,-12);
                    }
                    break;
                case "sun":
                    g.DrawEllipse(p,7,7,10,10);
                    for(int k=0;k<8;k++)
                    {
                        g.DrawLine(p,12,1.75f,12,3.85f);
                        g.TranslateTransform(12,12);g.RotateTransform(45);g.TranslateTransform(-12,-12);
                    }
                    break;
                case "check": L(new(5,12),new(10,17),new(19,7));break;
                case "exit":
                    g.DrawLine(p,12,2.5f,12,11);g.DrawArc(p,3,3,18,18,-57,294);break;
            }
            g.Restore(state);
        }
    }
}
