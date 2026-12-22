using System;
using System.Runtime.Serialization;
using System.Linq;
using System.Globalization;
using System.Security.Authentication;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PipDesk
{
    [DataContract] internal sealed class Place
    {
        [DataMember(Name="name")] public string Name {get;set;}
        [DataMember(Name="country")] public string Country {get;set;}
        [DataMember(Name="admin1")] public string Region {get;set;}
        [DataMember(Name="latitude",IsRequired=true)] public double Lat {get;set;}
        [DataMember(Name="longitude",IsRequired=true)] public double Lon {get;set;}
        public bool Valid{get{return !string.IsNullOrWhiteSpace(Name) && Math.Abs(Lat)<=90 && Math.Abs(Lon)<=180;}}
        public override string ToString(){return string.Join(", ",new[]{Name,Region,Country}.Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct());}
    }
    internal sealed class Weather : IDisposable
    {
        [DataContract] private class Matches{[DataMember(Name="results")] public Place[] Places {get;set;}}
        [DataContract] private class Forecast{[DataMember(Name="current",IsRequired=true)] public Current Value {get;set;}}
        [DataContract] internal class Current{
            [DataMember(Name="temperature_2m",IsRequired=true)] public double Temperature {get;set;}
            [DataMember(Name="weather_code",IsRequired=true)] public int Code {get;set;}
            public string Describe(bool fahrenheit){
                string condition=Code==0?"Clear":Code<=3?"Cloudy":Code<=48?"Fog":Code>=95?"Storm":
                    (Code>=71 && Code<=77 || Code==85 || Code==86)?"Snow":"Rain";
                return Math.Round(fahrenheit?Temperature*1.8+32:Temperature).ToString(CultureInfo.InvariantCulture)+(fahrenheit?"°F ":"°C ")+condition;
            }
        }
        private readonly HttpClient client;
        private CancellationTokenSource request=new CancellationTokenSource();
        private bool disposed;
        private Place selected;
        private long next;
        public Current Reading {get;private set;}
        public string Message {get;private set;}
        public Weather(){
            client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,SslProtocols=SslProtocols.Tls12});
            client.Timeout=TimeSpan.FromSeconds(8);
            client.MaxResponseContentBufferSize=64000;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PipDesk/2.3");
        }
        async Task<string> Fetch(string url,CancellationToken cancel){
            using(var response=await client.GetAsync(url,cancel)){
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync();
            }
        }
        public async Task<Place[]> Search(string query){
            var text=await Fetch("https://geocoding-api.open-meteo.com/v1/search?count=6&language=en&name="+Uri.EscapeDataString(query.Trim()),request.Token);
            return (Json.Parse<Matches>(text).Places??new Place[0]).Where(p=>p!=null && p.Valid).ToArray();
        }
        public static Current Parse(string text){
            var f=Json.Parse<Forecast>(text).Value;
            if(f==null || !(Math.Abs(f.Temperature)<120) || f.Code<0 || f.Code>99)throw new SerializationException();
            return f;
        }
        public void Reset(){
            request.Cancel();request.Dispose();request=new CancellationTokenSource();
            selected=null;Reading=null;Message=null;next=0;
        }
        public async Task Tick(bool enabled,Place city,long now){
            if(disposed)return;
            if(!enabled || city==null){
                if(selected!=null)Reset();
                return;
            }
            if(selected!=city){Reset();selected=city;}
            if(now<next)return;
            next=now+1200000;
            var token=request.Token;
            Message="Updating…";
            try{
                var url=string.Format(CultureInfo.InvariantCulture,"https://api.open-meteo.com/v1/forecast?latitude={0:F3}&longitude={1:F3}&current=temperature_2m,weather_code",city.Lat,city.Lon);
                var value=Parse(await Fetch(url,token));
                if(!token.IsCancellationRequested){Reading=value;Message="Updated "+DateTime.Now.ToString("HH:mm");}
            }catch(Exception){
                if(token.IsCancellationRequested)return;
                Reading=null;Message="Offline · retrying in 5 min";next=now+300000;
            }
        }
        public void Dispose(){disposed=true;request.Cancel();request.Dispose();client.Dispose();}
    }
}
