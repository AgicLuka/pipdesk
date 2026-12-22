using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PipDesk
{
    // Original 18-unit symbols. There is deliberately one neutral fallback.
    internal static class ProviderIcon
    {
        public static void Draw(Graphics g,string source,int x,int y,int size=18,bool mono=false)
        {
            var saved=g.Save();
            try{
                g.TranslateTransform(x,y);
                g.ScaleTransform(size/18f,size/18f);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                switch(source){
                    case "Claude":
                        using(var pen=new Pen(mono?Color.White:Color.FromArgb(255,154,109),2.1f)){
                            g.TranslateTransform(9,9);
                            g.RotateTransform(8);
                            for(int i=0;i<6;i++){
                                g.DrawLine(pen,0,-8,0,8);
                                g.RotateTransform(30);
                            }
                        }
                        break;
                    case "Codex":
                        using(var brush=new SolidBrush(mono?Color.White:Color.FromArgb(103,224,220)))
                        using(var pen=new Pen(mono?Color.Black:Color.FromArgb(12,40,52),1.9f)){
                            g.FillPolygon(brush,new[]{new Point(9,0),new Point(17,4),new Point(17,14),
                                new Point(9,18),new Point(1,14),new Point(1,4)});
                            g.DrawLines(pen,new[]{new Point(5,6),new Point(8,9),new Point(5,12)});
                            g.DrawLine(pen,9,12,14,12);
                        }
                        break;
                    case "Gemini":
                        using(var path=new GraphicsPath())
                        using(var gradient=new LinearGradientBrush(new Point(4,1),new Point(14,17),
                            Color.FromArgb(255,157,216),Color.FromArgb(91,167,255))){
                            path.AddBezier(9,0,10,5,13,8,18,9);
                            path.AddBezier(18,9,13,10,10,13,9,18);
                            path.AddBezier(9,18,8,13,5,10,0,9);
                            path.AddBezier(0,9,5,8,8,5,9,0);
                            g.FillPath(mono?Brushes.White:gradient,path);
                        }
                        break;
                    case "Antigravity":
                        using(var gradient=new LinearGradientBrush(new Point(1,0),new Point(17,0),Color.Cyan,Color.Orange)){
                            gradient.InterpolationColors=new ColorBlend(4){
                                Positions=new[]{0f,.35f,.7f,1f},
                                Colors=new[]{Color.DeepSkyBlue,Color.MediumSpringGreen,Color.Gold,Color.Salmon}};
                            using(var pen=new Pen(mono?Brushes.White:gradient,3.8f)){
                                g.DrawBezier(pen,1,14,6,14,5,3,9,3);
                                g.DrawBezier(pen,9,3,13,3,12,14,17,14);
                            }
                        }
                        break;
                    default:
                        using(var pen=new Pen(mono?Color.White:Color.FromArgb(161,187,209),1.7f)){
                            g.DrawPolygon(pen,new[]{new Point(1,6),new Point(9,2),new Point(17,6),new Point(9,10)});
                            g.DrawLines(pen,new[]{new Point(1,11),new Point(9,15),new Point(17,11)});
                        }
                        break;
                }
            }finally{g.Restore(saved);}
        }
    }
}
