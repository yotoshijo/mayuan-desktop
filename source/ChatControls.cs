using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Mayuan {
    internal sealed class ChatControls {
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
        [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")] static extern IntPtr Responding(IntPtr w,uint m,IntPtr a,IntPtr b,uint flags,uint ms,out IntPtr value);
        // Luminance of the two Chinese glyphs on the standard Weixin 4 send button at 125% DPI.
        // Normalized correlation works with both themes and with the disabled/active colors.
        static readonly byte[] label=Convert.FromBase64String("KSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpakcpKWo9KUdlKSkpKSllKSkpKWUpKSkpPWApKSkpKSkpT2UpKUdlKSlHYGpHKSk9VVspKSlPYCkpKWVbKSkpKSkpKWBVKSlVYCkpKSlVYCkpKSllTykpKWBHKWBVKSkpKSkpKSlqampqampqampqampqYCkpR1tPampqampqampqRykpKSkpKSkpPWo9KSkpKSkpKSkpKSkpKSkpKT1qKSkpKSkpKSkpKSkpKU9lKSkpKSkpKSkpW2pqRykpKSk9aikpKSkpKSkpKSkpKSllampqampqamopKSkpakdbampqampqampqVSkpKSkpKSlHaltPKSkpKVtgKSkpKWpHKSkpKT1qPSkpKSkpKSkpKSkpYFspZT0pKUdqPSkpKSlqRykpKSlgampbKSkpKSkpKSkpT2opKSlqR0dqTykpKSkpakcpKU9qZSkpYGpPKSkpKSkpPWpPKSkpKWVqRykpKSkpKWpHT2plKSkpKSkpalUpKSkpKWpVKSlVampPT2plKSkpKWpqaj0pKSkpKSkpKSkpKSkpKWBVPWpqVSkpKSkpPWpqYGBVKU9qampqampqampqYCkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSk=");
        const int LabelW=34,LabelH=17;
        internal Point Send,Editor;
        internal bool Enabled;
        internal bool Quoting;
        byte[] title;
        int ink;
        internal bool SameChat(ChatControls other) {
            if(other==null||title.Length!=other.title.Length)return false;
            int changed=0,limit=Math.Max(3,Math.Min(ink,other.ink)/60);
            for(int i=0;i<title.Length;i++)if(title[i]!=other.title[i] && ++changed>limit)return false;
            return true;
        }
        sealed class Pixels {
            internal readonly int W,H;readonly byte[] rgb;
            internal Pixels(Bitmap bitmap) {
                W=bitmap.Width;H=bitmap.Height;
                var d=bitmap.LockBits(new Rectangle(0,0,W,H),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                try{rgb=new byte[d.Stride*H];Marshal.Copy(d.Scan0,rgb,0,rgb.Length);}finally{bitmap.UnlockBits(d);}
            }
            public int Gray(int x,int y){int i=(y*W+x)*4;return (rgb[i]*11+rgb[i+1]*59+rgb[i+2]*30)/100;}
            public bool Green(int x,int y){int i=(y*W+x)*4;return rgb[i+1]>90 && rgb[i+1]-rgb[i+2]>45 && rgb[i+1]-rgb[i]>16;}
        }
        sealed class Samples {
            internal int[] dx,dy;internal double[] weight;internal double energy;internal int w,h;
            internal Samples(double scale) {
                w=(int)Math.Round(LabelW*scale);h=(int)Math.Round(LabelH*scale);
                int n=((LabelW+2)/3)*((LabelH+1)/2);
                dx=new int[n];dy=new int[n];weight=new double[n];
                int i=0;double mean=0;
                for(int y=0;y<LabelH;y+=2)for(int x=0;x<LabelW;x+=3,i++){
                    dx[i]=(int)Math.Round(x*scale);dy[i]=(int)Math.Round(y*scale);weight[i]=label[y*LabelW+x];mean+=weight[i];
                }
                mean/=n;
                for(i=0;i<n;i++){weight[i]-=mean;energy+=weight[i]*weight[i];}
            }
            internal double Score(Pixels p,int x,int y) {
                int bg=p.Gray(x-2,y+h/2);
                if(Math.Abs(bg-p.Gray(x+w+1,y+h/2))>15 || Math.Abs(bg-p.Gray(x+w/2,y-2))>15)return 0;
                double dot=0,sum=0,sq=0;
                for(int i=0;i<weight.Length;i++){int c=p.Gray(x+dx[i],y+dy[i]);sum+=c;sq+=c*c;dot+=c*weight[i];}
                double v=sq-sum*sum/weight.Length;
                return v>weight.Length*28?Math.Abs(dot)/Math.Sqrt(energy*v):0;
            }
        }
        static double[] scales={1.0,.94,1.06,.84,1.18};
        static bool Locate(Pixels p,double dpi,out Point center,out bool active) {
            center=Point.Empty;active=false;double best=.74;int sampleX=0,sampleY=0;
            foreach(var adjust in scales) {
                var t=new Samples(dpi/1.25*adjust);
                int left=Math.Max(3,p.W-(int)(142*dpi)),top=Math.Max(3,p.H-(int)(82*dpi));
                int right=p.W-t.w-Math.Max(4,(int)(8*dpi)),bottom=p.H-t.h-Math.Max(4,(int)(4*dpi));
                for(int y=top;y<=bottom;y++)for(int x=left;x<=right;x++){
                    var strength=t.Score(p,x,y);
                    if(strength<=best)continue;
                    best=strength;center=new Point(x+t.w/2,y+t.h/2);sampleX=x-2;sampleY=y+t.h/2;
                }
                if(best>.97)break;
            }
            if(center.IsEmpty)return false;
            active=p.Green(sampleX,sampleY);return true;
        }
        static int Divider(Pixels p,double scale) {
            int start=(int)(40*scale),end=Math.Min((int)(420*scale),p.W*3/5),last=start;
            for(int x=start;x<end-1;x++){
                int hits=0;
                for(int row=31;row<=64;row+=3){
                    int y=(int)(row*scale);
                    if(Math.Abs(p.Gray(x+1,y)-p.Gray(x-1,y))>=9)hits++;
                }
                if(hits>=10)last=x;
            }
            return last;
        }
        // Weixin 4 paints the reply preview underneath the text, just above
        // the toolbar. Its short vertical rule stays put for text and images.
        static bool QuoteVisible(Pixels p,int divider,Point send,double scale) {
            int y=send.Y-(int)Math.Round(29*scale);
            int gap=(int)Math.Ceiling(4*scale);
            int height=(int)Math.Round(13*scale);
            if(y-height<0 || divider+28*scale>=p.W)return false;
            for(int x=divider+(int)(17*scale);x<=divider+23*scale;x++) {
                int hits=0;
                for(int i=0;i<height;i++) {
                    int bg=p.Gray(x-gap,y-i);
                    if(Math.Abs(p.Gray(x+gap,y-i)-bg)<=6 && Math.Abs(p.Gray(x,y-i)-bg)>=9 &&
                       !p.Green(x,y-i))hits++;
                }
                if(hits>=height*.85)return true;
            }
            return false;
        }
        // The previous fixed offset can land on the quote, especially for
        // images. Find the top border of the native editor and use line one.
        static int EditorY(Pixels p,int divider,Point send,double scale,bool quoting) {
            int left=divider+(int)(36*scale),right=p.W-(int)(48*scale);
            int gap=(int)Math.Ceiling(3*scale);
            if(right-left>=80*scale) {
                for(int y=send.Y-(int)(52*scale);y>p.H/4 && y>gap && y>send.Y-220*scale;y--) {
                    int matches=0;
                    for(int i=0;i<12;i++) {
                        int x=left+(right-left)*i/11;
                        int line=p.Gray(x,y),below=p.Gray(x,y+gap),above=p.Gray(x,y-gap);
                        if(Math.Abs(line-below)>=8 && Math.Abs(line-above)>=8 && Math.Abs(above-below)<10)matches++;
                    }
                    if(matches>=11)return y+(int)Math.Round(17*scale);
                }
            }
            return send.Y-(int)Math.Round((quoting?79:48)*scale);
        }
        internal static ChatControls Inspect(IntPtr window) {
            IntPtr reply;if(Responding(window,0,IntPtr.Zero,IntPtr.Zero,2,150,out reply)==IntPtr.Zero)return null;
            var r=ChatDock.BoundsOf(window);if(r.Width<280||r.Height<230||r.Width>7000||r.Height>5000)return null;
            using(var bitmap=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppRgb)){
                using(var graphics=Graphics.FromImage(bitmap)){
                    var dc=graphics.GetHdc();bool ok;try{ok=PrintWindow(window,dc,2);}finally{graphics.ReleaseHdc(dc);}
                    if(!ok)return null;
                }
                var pix=new Pixels(bitmap);double scale=Math.Max(.75,ChatDock.GetDpiForWindow(window)/96.0);
                Point send;bool enabled;if(!Locate(pix,scale,out send,out enabled))return null;
                int divider=Divider(pix,scale),left=divider+(int)(6*scale),right=Math.Min(pix.W-(int)(95*scale),left+(int)(340*scale));
                int top=(int)(30*scale),bottom=(int)(67*scale);
                if(right<left+30||bottom>=pix.H)return null;
                var state=new ChatControls();state.title=new byte[((right-left+1)/2)*((bottom-top+1)/2)];
                int i=0;
                for(int y=top;y<bottom;y+=2) {
                    int bg=pix.Gray(right-1,y);
                    for(int x=left;x<right;x+=2){byte bit=(byte)(Math.Abs(pix.Gray(x,y)-bg)>32?1:0);state.title[i++]=bit;state.ink+=bit;}
                }
                if(state.ink<8)return null;
                Point origin=ScaledChatView.Origin(window);
                state.Send=new Point(send.X+r.Left-origin.X,send.Y+r.Top-origin.Y);
                state.Quoting=QuoteVisible(pix,divider,send,scale);
                state.Editor=new Point((divider+pix.W)/2+r.Left-origin.X,
                    EditorY(pix,divider,send,scale,state.Quoting)+r.Top-origin.Y);
                state.Enabled=enabled;return state;
            }
        }
    }
}
