using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Threading;

namespace PipDesk
{
    internal static class Wire
    {
        public static byte[] Orientation(int rotation)
        {
            if (rotation<0 || rotation>3) throw new ArgumentOutOfRangeException("rotation");
            int width=rotation>=2 ? 480 : 320, height=800-width;
            return new byte[] {0,0,0,0,0,121,(byte)(100+rotation),(byte)(width>>8),(byte)width,
                               (byte)(height>>8),(byte)height,0,0,0,0,0};
        }

        public static byte[] Window(int x,int y,int width,int height)
        {
            if (x<0 || y<0 || width<=0 || height<=0 || width>480 || height>480 || x>480-width || y>480-height)
                throw new ArgumentOutOfRangeException("window");
            // Four ten-bit inclusive coordinates, in network order, then display-bitmap.
            long bounds=((long)x<<30) | ((long)y<<20) | ((long)(x+width-1)<<10) | (uint)(y+height-1);
            return new byte[] { (byte)(bounds>>32),(byte)(bounds>>24),(byte)(bounds>>16),(byte)(bounds>>8),(byte)bounds,197 };
        }

        public static int Rgb565(int red,int green,int blue)
        {
            return ((red&248)<<8) | ((green&252)<<3) | (blue>>3);
        }
    }

    // Reject every other device, including other models with the same VID/PID.
    internal static class ScreenPort
    {
        private const string Instance=@"USB\VID_1A86&PID_5722\USB35INCHIPSV2";
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
        public static string Find()
        {
            uint node;
            if (CM_Locate_DevNodeW(out node,Instance,0)!=0) return null;
            using (var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+Instance+@"\Device Parameters")) {
                string port=key==null ? null : key.GetValue("PortName") as string;
                int n;
                return port!=null && port.StartsWith("COM",StringComparison.Ordinal) && int.TryParse(port.Substring(3),out n) && n>0 ? port : null;
            }
        }
    }

    // The full framebuffer stays local. A blink usually costs only a few rows over USB.
    internal sealed class FrameBuffer
    {
        private readonly int[] argb=new int[480*320];
        private readonly byte[] pixels=new byte[480*320*2];
        private readonly byte[] block=new byte[480*8];
        private readonly bool[] changed=new bool[480*320/(16*8)];

        public long Send(Bitmap image, bool full, Action<byte[],int> write, Func<bool> stopping=null)
        {
            int w=image.Width,h=image.Height;
            if (!(w==480 && h==320 || w==320 && h==480)) throw new ArgumentException("Expected 480 x 320 or 320 x 480");
            var bits=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try { Marshal.Copy(bits.Scan0,argb,0,argb.Length); }
            finally { image.UnlockBits(bits); }
            int columns=w/16,rows=h/8;
            Array.Clear(changed,0,changed.Length);
            for (int i=0;i<argb.Length;i++) {
                int p=argb[i],v=Wire.Rgb565((p>>16)&255,(p>>8)&255,p&255);
                int offset=i*2;
                if (pixels[offset]==(byte)v && pixels[offset+1]==(byte)(v>>8)) continue;
                pixels[offset]=(byte)v;
                pixels[offset+1]=(byte)(v>>8);
                if (full) continue;
                changed[(i/w/8)*columns+i%w/16]=true;
            }
            if (full) return Region(w,0,0,w,h,write,stopping);
            // Merge adjacent tiles. A twinkling star and the activity meter can change
            // at once without resending the large, unchanged area between them.
            long total=0;
            for (int y=0;y<rows;y++) for (int x=0;x<columns;x++) {
                if (!changed[y*columns+x]) continue;
                int end=x+1,bottom=y+1;
                while (end<columns && changed[y*columns+end]) end++;
                while (bottom<rows) {
                    int k=x;
                    while (k<end && changed[bottom*columns+k]) k++;
                    if (k!=end) break;
                    bottom++;
                }
                for (int k=y;k<bottom;k++) Array.Clear(changed,k*columns+x,end-x);
                long sent=Region(w,x*16,y*8,(end-x)*16,(bottom-y)*8,write,stopping);
                if(sent<0)return -1;
                total+=sent;
            }
            return total;
        }

        private long Region(int w,int left,int top,int width,int height,Action<byte[],int> write,Func<bool> stopping)
        {
            // Complete each declared rectangle before any control command, including sleep.
            int lines=4*(32768/(width*8));
            long total=0;
            for(int start=top;start<top+height;start+=lines){
                if(stopping!=null && stopping())return -1;
                int count=Math.Min(lines,top+height-start);
                write(Wire.Window(left,start,width,count),6);
                for (int y=start;y<start+count;y+=4) {
                    for (int line=0;line<4;line++)
                        Buffer.BlockCopy(pixels,((y+line)*w+left)*2,block,line*width*2,width*2);
                    write(block,width*8);
                }
                total+=6+width*count*2;
            }
            return total;
        }
    }

    // One writer owns the serial stream. An interrupted frame is never a delta base.
    internal sealed class PanelWriter
    {
        readonly FrameBuffer buffer=new FrameBuffer();
        readonly Action<byte[],int> write;
        readonly Action<int> wait;
        readonly Action gap;
        int orientation=-1,level=-1;
        bool repaint;
        public bool Ready { get {return orientation>=0;} }

        public PanelWriter(Action<byte[],int> send,Action<int> delay,Action pause=null){write=send;wait=delay;gap=pause??delegate{};}
        public void Invalidate(){orientation=level=-1;}
        // Resend every pixel without wake or orientation commands. Clears stray corruption without a visible restart.
        public void Repaint(){repaint=true;}
        void Command(byte[] packet){write(packet,packet.Length);wait(65);}
        public void Off(){Invalidate();Command(new byte[]{0,0,0,0,0,108});}

        public void Draw(Bitmap image,int rotation,int brightness,Func<bool> stopping)
        {
            if(image.Width!=(rotation>=2?480:320) || image.Height!=800-image.Width)
                throw new ArgumentException("Frame and orientation disagree");
            bool full=orientation!=rotation,light=full || level!=brightness;
            Invalidate();
            if(stopping!=null && stopping())return;
            if(full){
                // The old layout can survive when bitmap commands are sent with the display off.
                Command(new byte[]{0,0,0,0,0,109});
                if(stopping!=null && stopping())return;
                Command(Wire.Orientation(rotation));
            }
            if(stopping!=null && stopping())return;
            if(light){
                int dim=255-255*Math.Max(10,Math.Min(100,brightness))/100;
                Command(new byte[]{(byte)(dim>>2),(byte)(dim<<6),0,0,0,110});
            }
            // Pace whole-screen transfers. Deltas only get a sub-millisecond gap after each header:
            // Thread.Sleep(1) lasts about 13 ms on Windows, which cost 0.1 to 0.3 s per animated frame.
            bool whole=full || repaint;
            long sent=buffer.Send(image,whole,(packet,length)=>{
                write(packet,length);
                if(whole)wait(length==6?15:3);
                else if(length==6)gap();
            },stopping);
            if(sent<0)return;
            orientation=rotation;
            level=brightness;
            repaint=false;
        }
    }

    internal sealed class Display : IDisposable
    {
        private readonly PanelWriter panel;
        private SerialPort port;
        private long retry, recheck, repaintAt;
        const long RepaintEvery=20*60*1000;
        public string Status { get; private set; }
        public string Error { get; private set; }
        public long Bytes { get; private set; }
        public bool Connected { get { return port!=null && port.IsOpen && panel.Ready; } }

        public Display() { panel=new PanelWriter(Write,Thread.Sleep,Gap);Status="Looking for display"; }
        static void Gap(){
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(clock.ElapsedTicks<System.Diagnostics.Stopwatch.Frequency/3000)Thread.SpinWait(32);
        }
        public void Redraw(){panel.Invalidate();retry=recheck=0;}
        private void Write(byte[] data,int length) { port.Write(data,0,length); Bytes+=length; }

        public void Update(Bitmap image,int rotation,int brightness,long now,Func<bool> stopping=null)
        {
            if (now<retry) return;
            try {
                if (port==null || now>=recheck) {
                    var name=ScreenPort.Find();
                    recheck=now+2000;
                    if (port!=null && (!port.IsOpen || port.PortName!=name)) Dispose();
                    if (name==null) { Status="Waiting for USB display"; retry=now+2000; return; }
                    if (port==null) {
                        port=new SerialPort(name,115200) {
                            Handshake=Handshake.RequestToSend, DtrEnable=true, WriteTimeout=800, ReadTimeout=500
                        };
                        port.Open();
                        Thread.Sleep(150);
                        if (ScreenPort.Find()!=name) throw new IOException("USB display changed");
                    }
                }
                if(repaintAt==0 || !panel.Ready)repaintAt=now+RepaintEvery;
                else if(now>=repaintAt){panel.Repaint();repaintAt=now+RepaintEvery;}
                panel.Draw(image,rotation,brightness,stopping);
                Status="USB connected on "+port.PortName;
                Error=null;
            } catch (Exception e) {
                if (!(e is IOException || e is UnauthorizedAccessException || e is TimeoutException ||
                      e is InvalidOperationException || e is ArgumentException)) throw;
                Error=e.Message;
                // Win32 error 31: the screen's USB controller stopped answering. Only a power cycle helps.
                bool hung=(e.HResult&0xFFFF)==31;
                Status=e is UnauthorizedAccessException ? "Port busy or access denied" :
                    hung ? "Screen not responding. Unplug it for 5 seconds and plug it back in" : "USB retry in 3 seconds";
                Dispose();
                retry=now+3000;
            }
        }

        public void TurnOff()
        {
            if (port!=null && port.IsOpen) {
                try { panel.Off(); }
                catch (IOException) { }
                catch (InvalidOperationException) { }
                catch (TimeoutException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public void Dispose()
        {
            if (port!=null) {
                try { port.Dispose(); } catch (IOException) { } catch (InvalidOperationException) { }
                port=null;
            }
            Redraw();
        }
    }
}
