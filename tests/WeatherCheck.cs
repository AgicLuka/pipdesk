using System;
using PipDesk;
class WeatherCheck {
    static int Main(){
        using(var service=new Weather()){
            service.Tick(false,null,1).GetAwaiter().GetResult();
            if(service.Message!=null || service.Reading!=null)return 1;
            var results=service.Search("Berlin").GetAwaiter().GetResult();
            if(results.Length==0)return 2;
            service.Tick(true,results[0],1000).GetAwaiter().GetResult();
            Console.WriteLine("Place search returned "+results.Length+" candidates. Forecast received: "+(service.Reading!=null));
            return service.Reading!=null?0:3;
        }
    }
}
