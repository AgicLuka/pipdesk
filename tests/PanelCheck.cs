using System;
using System.Drawing;
using System.IO.Ports;
using System.Threading;
using PipDesk;

// Independent, paced, full-screen test. Requires the exact USB display, not a COM number.
internal static class PanelCheck
{
    static int Main(string[] args)
    {
        if(args.Length!=1 || Array.IndexOf(new[]{"--solid","--portrait","--white","--scene"},args[0])<0) return 2;
        string name=ScreenPort.Find();
        if(name==null) {Console.WriteLine("No USB35INCHIPSV2");return 3;}
        int angle=args[0]=="--portrait" || args[0]=="--white"?0:2;
        int w=angle==2?480:320,h=800-w;
        using(var port=new SerialPort(name,115200){Handshake=Handshake.RequestToSend,DtrEnable=true,WriteTimeout=2000})
        using(var bmp=new Bitmap(w,h)){
            if(args[0]=="--scene"){
                using(var picture=Image.FromFile(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Horizon.png")))
                using(var graphics=Graphics.FromImage(bmp)) graphics.DrawImageUnscaled(picture,0,0);
            }else{
                using(var g=Graphics.FromImage(bmp))
                using(var brush=new SolidBrush(angle==2?Color.FromArgb(52,151,192):Color.FromArgb(42,160,119))){
                    g.Clear(Color.FromArgb(255,215,145));g.FillRectangle(brush,8,8,w-16,h-16);
                }
            }
            port.Open();
            if(ScreenPort.Find()!=name)return 4;
            Thread.Sleep(150);
            Action<byte[]> command=bytes=>{port.Write(bytes,0,bytes.Length);Thread.Sleep(65);};
            command(new byte[]{0,0,0,0,0,109});
            command(Wire.Orientation(angle));
            command(new byte[]{16,0,0,0,0,110});
            if(args[0]=="--white")command(new byte[]{0,0,0,0,0,102});
            else{
                long total=new FrameBuffer().Send(bmp,true,(data,length)=>{
                    port.Write(data,0,length);
                    Thread.Sleep(length==6?15:3);
                });
                Console.WriteLine("Full image bytes incl. header: "+total);
            }
            Thread.Sleep(300);
            Console.WriteLine(name+" "+args[0]+" "+w+"x"+h+" queue="+port.BytesToWrite);
        }
        return 0;
    }
}
