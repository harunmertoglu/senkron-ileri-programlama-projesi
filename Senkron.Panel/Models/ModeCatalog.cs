using System.Collections.ObjectModel;

namespace Senkron.Panel.Models;

// Bütün modların durduğu ortak defter.
// Cihazlar ekranı ve Modlar ekranı AYNI defteri kullanır.
public class ModeCatalog
{
    // İçerikler ÖRNEKTİR. Gerçek içerik ekip ve hocayla netleştirilecek.
    public ObservableCollection<ModeDefinition> Modes { get; } = new()
    {
        new ModeDefinition
        {
            Name = "Normal",
            InternetOpen = true,
            IsLocked = true
        },
        new ModeDefinition
        {
            Name = "Ders",
            InternetOpen = true,
            BlockedApps = new List<string> { "Steam", "Discord" }
        },
        new ModeDefinition
        {
            Name = "Sınav",
            InternetOpen = false,
            NeedsEndTime = true,
            BlockedApps = new List<string> { "Chrome", "Edge" }
        }
    };
}