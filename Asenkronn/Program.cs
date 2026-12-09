//using System;
//using System.Security;
//using System.Threading;

//class Program
//{
//    static void Main()
//    {
//        Thread t1 = new Thread(Yazdir);
//        t1.Start();
//        Console.WriteLine("ana program calısıyor.");



//        ThreadPool.QueueUserWorkItem(Yazdir, "İş 1");
//        ThreadPool.QueueUserWorkItem(Yazdir, "İş 2");
//        ThreadPool.QueueUserWorkItem(Yazdir, "İş 3");


//        Console.WriteLine("ana program calısıo");
//        Console.ReadLine();


//    }

//    static void Yazdir(object veri)
//    {
//        Console.WriteLine(veri +"basladı.Thread ID: " + Thread.CurrentThread.ManagedThreadId);
//        Thread.Sleep(2000);
//        Console.WriteLine(veri + "tamamlandı");

//    }
//}


using System;
using System.Threading;
using System.Threading.Tasks;
class Program
{
    //    static void Main()
    //    {
    //        Console.WriteLine("ana thread ıd: " + Thread.CurrentThread.ManagedThreadId);

    //        Thread t1 = new Thread(Yazdir);
    //        Console.WriteLine("thread aktif mi" + t1.IsAlive);

    //        t1.Start();
    //        Console.WriteLine("thread aktif mi: " + t1.IsAlive);

    //        t1.Join();
    //        Console.WriteLine("thread aktif mi :" + t1.IsAlive);
    //        Console.WriteLine("ana program tamamlandı");


    //    }

    //    static void Yazdir()
    //    {
    //        Console.WriteLine("yeni thread calısıyor");
    //        Console.WriteLine("yeni thread ıd" + Thread.CurrentThread.ManagedThreadId);

    //        Thread.Sleep(2000);

    //        Console.WriteLine("yeni thread tamamlandı");
    //    }


    //static async Task Main()
    //{
    //    Console.WriteLine("1.ana program basladı");
    //        await Task.Run(() =>
    //        {
    //            Console.WriteLine("2.arka plan ısı basladı");
    //            Task.Delay(2000).Wait();
    //            Console.WriteLine("3.arkqabılan ısı bıttı");
    //        });

    //        Console.WriteLine("4. ana program bıttı");
    //}

    //static void Main()
    //{
    //    Console.WriteLine("ana program basladı");
    //    Task arkaplanGorevi = Task.Run(() =>
    //    {
    //        Console.WriteLine("arkaplan baslaadı");
    //        Task.Delay(2000).Wait();
    //        Console.WriteLine("arkaplan bıttı");
    //    });

    //    Console.WriteLine("ana ıs yapılıyor");

    //    arkaplanGorevi.Wait();
    //    Console.WriteLine("ana program sonlandı");
    //}

    //static async Task Main()
    //{
    //    Console.WriteLine("mutfaga gir");

    //    Task su = suKaynatAsync();
    //    Console.WriteLine("kahvaltı tabagı hazırla");

    //    await su;
    //    Console.WriteLine("cayı demlıom");
    //}

    //static async Task suKaynatAsync()
    //{
    //    Console.WriteLine("suyu ocaga koydum");
    //    await Task.Delay(2000);// baska bır ıs yapılabılır
    //    Console.WriteLine("su kaynadı");
    //}




    //static void Main()
    //{
    //    Thread harita = new Thread(HaritaYukle);
    //    Thread muzik = new Thread(MuzikYukle);

    //    harita.Start();
    //    muzik.Start();

    //    Console.WriteLine("Menü hazırlanıyor");

    //    harita.Join();
    //    muzik.Join();

    //    Console.WriteLine("Oyun hazır");
    //    Console.WriteLine("Harita thread'i canlı mı? " + harita.IsAlive);
    //}

    //static void HaritaYukle()
    //{
    //    Thread.Sleep(2000);
    //    Console.WriteLine("Harita yüklendi");
    //}

    //static void MuzikYukle()
    //{
    //    Thread.Sleep(1000);
    //    Console.WriteLine("Müzik yüklendi");
    //}


    //static async Task Main()
    //{
    //    Task oyuncuGorevi = Task.Run(async () =>
    //    {
    //        await Task.Delay(2000);
    //        Console.WriteLine("oyuncu bılgileri yuklendı");
    //    });

    //    Task envanterGorevi = Task.Run(async() =>
    //    {
    //        await Task.Delay(1000);
    //        Console.WriteLine("envanter oldu");
    //    });

    //    Console.WriteLine("giris ekranı gosterılıyor.");

    //    await oyuncuGorevi;
    //    await envanterGorevi;

    //    Console.WriteLine("Oyuna girildi");
    //}


    static int puan = 0;

    static void Main()
    {
        Thread hesaplama = new Thread(PuanHesapla);
        Thread bonus = new Thread(BonusEkle);

        hesaplama.Start();
        hesaplama.Join();

        bonus.Start();
        bonus.Join();

        Console.WriteLine("son puan " + puan);
    }

    static void PuanHesapla()
    {
        Thread.Sleep(1000);
        puan = 80;
    }

    static void BonusEkle()
    {
        puan = puan + 10;
    }

















}




























