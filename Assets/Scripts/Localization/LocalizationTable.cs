using System.Collections.Generic;

namespace RTS.Localization
{
    /// <summary>
    /// İngilizce → Türkçe çeviri tablosu. Anahtar, oyunda kullanılan İngilizce metnin kendisidir.
    /// "{0}", "{1}" ... içeren anahtarlar şablondur: <see cref="Loc.F"/> ile biçimlenir ya da
    /// <see cref="Loc.T"/> birleştirilmiş İngilizce metni bu şablonlarla eşleştirerek çevirir.
    /// "material:" önekli anahtarlar yalnızca malzeme adları içindir (<see cref="Loc.TMaterial"/>).
    /// Yeni bir arayüz metni eklendiğinde Türkçe karşılığı buraya eklenmelidir
    /// (EditMode testleri yer tutucu uyumunu ve kod içindeki Loc.T / Loc.F metinlerinin tabloda olduğunu kontrol eder).
    /// </summary>
    public static class LocalizationTable
    {
        public static readonly Dictionary<string, string> Turkish = new Dictionary<string, string>
        {
            // =================================================================
            // Ana menü
            // =================================================================
            { "Real Time Strategy Game", "Gerçek Zamanlı Strateji Oyunu" },
            { "Play", "Oyna" },
            { "Statistics", "İstatistikler" },
            { "Settings", "Ayarlar" },
            { "Quit", "Çıkış" },
            { "Back", "Geri" },

            // =================================================================
            // Ayarlar
            // =================================================================
            { "SETTINGS", "AYARLAR" },
            { "Language", "Dil" },
            { "Display Mode", "Görüntü Modu" },
            { "Display Mode: {0}", "Görüntü Modu: {0}" },
            { "Full Screen", "Tam Ekran" },
            { "Windowed", "Pencere" },
            { "Music", "Müzik" },
            { "Brightness", "Parlaklık" },
            { "On", "Açık" },
            { "Off", "Kapalı" },
            { "Reset", "Sıfırla" },
            { "Changes are applied instantly and saved.", "Değişiklikler anında uygulanır ve kaydedilir." },

            // =================================================================
            // İstatistikler
            // =================================================================
            { "Your career statistics are saved locally on this device.", "Kariyer istatistiklerin bu cihazda yerel olarak saklanır." },
            { "Matches", "Maçlar" },
            { "Units & Buildings", "Birimler ve Binalar" },
            { "Resources Gathered", "Toplanan Kaynaklar" },
            { "Other", "Diğer" },
            { "Matches Played", "Oynanan Maç" },
            { "Matches Won", "Kazanılan Maç" },
            { "Matches Lost", "Kaybedilen Maç" },
            { "Win Rate", "Kazanma Oranı" },
            { "Units Trained", "Eğitilen Birim" },
            { "Enemy Units Destroyed", "Yok Edilen Düşman Birimi" },
            { "Units Lost", "Kaybedilen Birim" },
            { "Buildings Built", "İnşa Edilen Bina" },
            { "Total Resources", "Toplam Kaynak" },
            { "Enemy Buildings Destroyed", "Yıkılan Düşman Binası" },
            { "Techs Researched", "Araştırılan Teknoloji" },
            { "Best Win Streak", "En İyi Galibiyet Serisi" },
            { "Time Played", "Oynama Süresi" },
            { "Reset Statistics", "İstatistikleri Sıfırla" },
            { "Click again to confirm", "Onaylamak için tekrar tıkla" },

            // =================================================================
            // Lobi / Oda
            // =================================================================
            { "Lobby", "Lobi" },
            { "Create a room, pick one from the list or join with a room code", "Oda kur, listeden bir oda seç ya da oda koduyla katıl" },
            { "Create a new room or join an open one", "Yeni bir oda kur ya da açık bir odaya katıl" },
            { "Player Name", "Oyuncu Adı" },
            { "Enter Player Name...", "Oyuncu adını gir..." },
            { "Create Room", "Oda Kur" },
            { "Room name (optional)", "Oda adı (isteğe bağlı)" },
            { "Public", "Herkese Açık" },
            { "Private", "Özel" },
            { "Join with Code", "Kodla Katıl" },
            { "Enter 4-digit room code", "4 haneli oda kodunu gir" },
            { "Join", "Katıl" },
            { "Open Rooms", "Açık Odalar" },
            { "No active rooms found. Create a new room!", "Aktif oda bulunamadı. Yeni bir oda kur!" },
            { "Rooms hold 2 players  ·  Private rooms can only be joined with their code", "Odalar 2 kişiliktir  ·  Özel odalara yalnızca kodla katılınabilir" },
            { "Rooms hold 2 players  ·  The host picks the game mode", "Odalar 2 kişiliktir  ·  Oyun modunu oda sahibi seçer" },
            { "Game Room", "Oyun Odası" },
            { "Players", "Oyuncular" },
            { "Leave Room", "Odadan Ayrıl" },
            { "Start Game", "Oyunu Başlat" },
            { "Code:", "Kod:" },
            { "Mode: {0}", "Mod: {0}" },
            { "Empty", "Boş" },
            { "Waiting for player...", "Oyuncu bekleniyor..." },
            { "PLAYER {0}", "OYUNCU {0}" },
            { "HOST", "KURUCU" },
            { "YOU", "SEN" },
            { "Room {0}", "Oda {0}" },
            { "Could not create the room. Please try again.", "Oda kurulamadı. Lütfen tekrar dene." },
            { "Room code must be exactly {0} digits.", "Oda kodu tam olarak {0} haneli olmalı." },
            { "Could not join the room. Please try again.", "Odaya katılınamadı. Lütfen tekrar dene." },
            { "Create Room Failed: {0} ({1})", "Oda kurulamadı: {0} ({1})" },
            { "Room not found.", "Oda bulunamadı." },
            { "No room found with code {0}.", "{0} koduyla bir oda bulunamadı." },
            { "This room is full.", "Bu oda dolu." },
            { "This room is closed (the game has already started).", "Bu oda kapalı (oyun çoktan başladı)." },
            { "Join Room Failed: {0} ({1})", "Odaya katılınamadı: {0} ({1})" },
            { "Disconnected: {0}", "Bağlantı kesildi: {0}" },

            // =================================================================
            // Oyun modları
            // =================================================================
            { "Medieval", "Ortaçağ" },
            { "Sci-Fi", "Bilim Kurgu" },

            // =================================================================
            // Birim, bina ve kaynak adları (her iki tema)
            // =================================================================
            { "Worker", "İşçi" },
            { "Villager", "Köylü" },
            { "Spearman", "Mızrakçı" },
            { "Archer", "Okçu" },
            { "Cavalry", "Süvari" },
            { "Engineer", "Mühendis" },
            { "Marine", "Piyade" },
            { "Sniper", "Keskin Nişancı" },
            { "Tank", "Tank" },
            { "Marine or Sniper", "Piyade veya Keskin Nişancı" },
            { "Spearman or Archer", "Mızrakçı veya Okçu" },

            { "Building", "Bina" },
            { "Town Center", "Şehir Merkezi" },
            { "House", "Ev" },
            { "Barracks", "Kışla" },
            { "Stable", "Ahır" },
            { "Blacksmith", "Demirci" },
            { "Mine", "Maden" },
            { "Archer Tower", "Okçu Kulesi" },
            { "Wall", "Duvar" },
            { "Farm", "Tarla" },
            { "Command Center", "Komuta Merkezi" },
            { "Habitat", "Yaşam Modülü" },
            { "Armory", "Cephanelik" },
            { "Vehicle Bay", "Araç Hangarı" },
            { "Tech Lab", "Teknoloji Lab." },
            { "Gold Refinery", "Altın Rafinerisi" },
            { "Rocket Turret", "Roket Tareti" },
            { "Hydro Farm", "Hidro Tarla" },

            { "Wood", "Odun" },
            { "Food", "Yiyecek" },
            { "Gold", "Altın" },

            // =================================================================
            // Yükseltmeler ve malzemeler
            // =================================================================
            { "material:Wood", "Ahşap" },
            { "Copper", "Bakır" },
            { "Iron", "Demir" },
            { "Platinum", "Platin" },
            { "Meteorite", "Meteorit" },
            { "Obsidian", "Obsidyen" },
            { "Titanium", "Titanyum" },
            { "Stone", "Taş" },
            { "Brick", "Tuğla" },
            { "Cement", "Çimento" },
            { "None", "Yok" },
            { "Weapons", "Silahlar" },
            { "Armor", "Zırh" },
            { "Walls", "Duvarlar" },
            { "No Armor", "Zırh Yok" },
            { "Wood Weapons", "Ahşap Silahlar" },
            { "Wood Armor", "Ahşap Zırh" },
            { "Wood Wall", "Ahşap Duvar" },
            { "{0} Weapons", "{0} Silahlar" },
            { "{0} Armor", "{0} Zırh" },
            { "{0} Wall", "{0} Duvar" },
            { "+{0}% damage", "+%{0} hasar" },
            { "-{0}% damage taken", "Alınan hasar -%{0}" },
            { "walls {0} HP", "Duvarlar {0} can" },

            // =================================================================
            // HUD: duraklatma / maç sonu
            // =================================================================
            { "Pause", "Duraklat" },
            { "Paused", "Duraklatıldı" },
            { "Resume", "Devam Et" },
            { "Leave Match", "Maçtan Ayrıl" },
            { "Match Over", "Maç Bitti" },
            { "Main Menu", "Ana Menü" },
            { "Play Again", "Tekrar Oyna" },
            { "Opponent Left", "Rakip Ayrıldı" },
            { "Waiting... ({0}/{1})", "Bekleniyor... ({0}/{1})" },
            { "Accept Rematch ({0}/{1})", "Rövanşı Kabul Et ({0}/{1})" },
            { "VICTORY!", "ZAFER!" },
            { "DEFEAT!", "YENİLGİ!" },
            { "Your opponent wants a rematch!", "Rakibin rövanş istiyor!" },

            // =================================================================
            // HUD: üst bar / araştırma
            // =================================================================
            { "Researching: {0} ({1}%)", "Araştırılıyor: {0} (%{1})" },
            { "Weapons: {0}  |  Armor: {1}  |  Walls: {2}", "Silahlar: {0}  |  Zırh: {1}  |  Duvarlar: {2}" },
            { "{0} completed!", "{0} tamamlandı!" },
            { "{0} completed! {1}.", "{0} tamamlandı! {1}." },
            { "{0} cancelled: research building was destroyed. Resources refunded.", "{0} iptal edildi: araştırma binası yıkıldı. Kaynaklar iade edildi." },

            // =================================================================
            // HUD: seçim paneli
            // =================================================================
            { "No Selection", "Seçim Yok" },
            { "Click a unit or drag to select a group.", "Bir birime tıkla ya da sürükleyerek grup seç." },
            { "HP", "CAN" },
            { "DMG", "HASAR" },
            { "SPD", "HIZ" },
            { "WEAPON", "SİLAH" },
            { "ARMOR", "ZIRH" },
            { "ROCKET", "ROKET" },
            { "RELOAD", "DOLUM" },
            { "RANGE", "MENZİL" },
            { "{0} dmg", "{0} hasar" },
            { "2x vs {0}", "{0} karşısında 2x" },
            { "Extinguishing fire", "Yangını söndürüyor" },
            { "Running to the fire", "Yangına koşuyor" },
            { "Gathering {0}", "{0} topluyor" },
            { "Carrying: {0}", "Taşıyor: {0}" },
            { "On fire!", "Yanıyor!" },
            { "Under construction", "İnşa ediliyor" },
            { "Training queue", "Eğitim sırası" },
            { "WORKER", "İŞÇİ" },
            { "+{0} gold / {1}s", "+{0} altın / {1} sn" },
            { "Producing {0}", "Üretiyor: {0}" },
            { "Worker on the way", "İşçi yolda" },
            { "Idle - assign a worker ({0})", "Boşta - bir işçi ata ({0})" },
            { "MATERIAL", "MALZEME" },
            { "Next: {0} ({1} HP)", "Sonraki: {0} ({1} can)" },
            { "MAX", "MAKS" },
            { "rocket", "roket" },
            { "arrow", "ok" },
            { "{0} dmg {1} / {2}s, range {3}", "{0} hasarlı {1} / {2} sn, menzil {3}" },
            { "SOLDIER", "ASKER" },
            { "On duty - {0}", "Görevde - {0}" },
            { "Soldier on the way", "Asker yolda" },
            { "Unmanned - assign a {0}", "Boş - bir {0} ata" },
            { "+{0} more", "+{0} daha" },
            { "Going to the {0}", "Gidiyor: {0}" },
            { "Guarding the {0}", "Nöbette: {0}" },
            { "Mining gold at the {0}", "Altın çıkarıyor: {0}" },
            { "Going to harvest wheat", "Buğday hasadına gidiyor" },
            { "Going to plant wheat", "Buğday ekmeye gidiyor" },
            { "Harvesting wheat", "Buğday hasat ediyor" },
            { "Planting wheat", "Buğday ekiyor" },
            { "Only {0}s can attack the {1}!", "{1} yapısına yalnızca {0} birimleri saldırabilir!" },
            { "Only a {0} can man the {1}.", "{1} yalnızca {0} tarafından kullanılabilir." },
            { "Only an {0} can man the {1}.", "{1} yalnızca {0} tarafından kullanılabilir." },

            // =================================================================
            // HUD: komut butonları
            // =================================================================
            { "Done", "Tamamlandı" },
            { "Researching...", "Araştırılıyor..." },
            { "Busy", "Meşgul" },
            { "Mining", "Kazıyor" },
            { "On the way", "Yolda" },
            { "Remove Worker", "İşçiyi Çıkar" },
            { "Assign Worker", "İşçi Ata" },
            { "{0} slot", "{0} yer" },
            { "On duty", "Görevde" },
            { "Remove Soldier", "Askeri Çıkar" },
            { "Assign Soldier", "Asker Ata" },
            { "Free", "Ücretsiz" },

            // =================================================================
            // Felaketler (yangın / salgın)
            // =================================================================
            { "Loss:", "Kayıp:" },
            { "There is a fire! Loss: {0}", "Yangın çıktı! Kayıp: {0}" },
            { "The fire is out. Loss: {0}", "Yangın söndü. Kayıp: {0}" },
            { "{0}  ·  Extinguishing: {1} left", "{0}  ·  Söndürülüyor: {1} kaldı" },
            { "{0}  ·  Workers on the way ({1} to put it out)", "{0}  ·  İşçiler yolda (söndürmek için {1})" },
            { "The burning building was lost.", "Yanan bina kaybedildi." },
            { "Fire extinguished!", "Yangın söndürüldü!" },
            { "1 unit", "1 birim" },
            { "{0} units", "{0} birim" },
            { "There is a plague! Loss: {0}", "Salgın var! Kayıp: {0}" },
            { "The plague is over. Loss: {0}", "Salgın sona erdi. Kayıp: {0}" },
            { "The plague is over.", "Salgın sona erdi." },
            { "Time left: {0}", "Kalan süre: {0}" },

            // =================================================================
            // Komut retleri (GameCommands)
            // =================================================================
            { "Match has ended, commands are locked.", "Maç bitti, komutlar kilitlendi." },
            { "Workers are busy fighting the fire!", "İşçiler yangınla mücadele ediyor!" },
            { "Match ended.", "Maç bitti." },
            { "No units selected to move.", "Hareket ettirilecek birim seçilmedi." },
            { "No units selected to attack.", "Saldıracak birim seçilmedi." },
            { "Invalid attack target.", "Geçersiz saldırı hedefi." },
            { "No Worker selected to gather resources.", "Kaynak toplayacak İşçi seçilmedi." },
            { "Invalid resource node.", "Geçersiz kaynak noktası." },
            { "At least one Worker must be selected to build.", "İnşa için en az bir İşçi seçilmeli." },
            { "Enemy units are in the way.", "Düşman birimleri yolu kapatıyor." },
            { "Cannot build on farmland.", "Tarla üzerine inşa edilemez." },
            { "Not enough resources to build.", "İnşa için yeterli kaynak yok." },
            { "Farming unavailable.", "Tarım kullanılamıyor." },
            { "Farming is not available.", "Tarım kullanılamıyor." },
            { "Not enough wood for a farm.", "Tarla için yeterli odun yok." },
            { "No Worker selected to farm.", "Tarlada çalışacak İşçi seçilmedi." },
            { "Invalid farm.", "Geçersiz tarla." },
            { "You can only work on your own farms.", "Yalnızca kendi tarlalarında çalışabilirsin." },
            { "No Worker selected to work in the mine.", "Madende çalışacak İşçi seçilmedi." },
            { "This {0} already has a worker ({1}/{2}).", "{0}: zaten bir işçi çalışıyor ({1}/{2})." },
            { "No selected Worker can work in the mine.", "Seçili İşçilerden hiçbiri madende çalışamaz." },
            { "The worker could not be assigned to the {0}.", "İşçi şuraya atanamadı: {0}." },
            { "No available Worker to assign.", "Atanabilecek boşta İşçi yok." },
            { "Invalid mine.", "Geçersiz maden." },
            { "You can only manage your own mines.", "Yalnızca kendi madenlerini yönetebilirsin." },
            { "There is no worker in this {0}.", "{0}: içeride işçi yok." },
            { "The worker could not be removed.", "İşçi çıkarılamadı." },
            { "You can only work in your own mines.", "Yalnızca kendi madenlerinde çalışabilirsin." },
            { "The {0} is not finished yet.", "{0} henüz tamamlanmadı." },
            { "No soldier selected.", "Asker seçilmedi." },
            { "This {0} already has a soldier ({1}/{2}).", "{0}: zaten bir asker görevde ({1}/{2})." },
            { "The soldier could not be assigned to the {0}.", "Asker şuraya atanamadı: {0}." },
            { "No available {0} to assign.", "Atanabilecek boşta {0} yok." },
            { "Invalid tower.", "Geçersiz kule." },
            { "You can only manage your own towers.", "Yalnızca kendi kulelerini yönetebilirsin." },
            { "There is no soldier in this {0}.", "{0}: görevde asker yok." },
            { "The soldier could not be removed.", "Asker çıkarılamadı." },
            { "Invalid soldier.", "Geçersiz asker." },
            { "Invalid building.", "Geçersiz bina." },
            { "You can only construct your own buildings.", "Yalnızca kendi binalarını inşa edebilirsin." },
            { "This building is already constructed.", "Bu bina zaten inşa edilmiş." },
            { "No selected Worker found to construct.", "İnşa edecek seçili İşçi bulunamadı." },
            { "No building selected for training.", "Eğitim için bina seçilmedi." },
            { "Training queue is full! (Max {0})", "Eğitim sırası dolu! (En fazla {0})" },
            { "Not enough resources!", "Yeterli kaynak yok!" },
            { "No building selected for research.", "Araştırma için bina seçilmedi." },
            { "Building must belong to you and be completed.", "Bina sana ait ve tamamlanmış olmalı." },
            { "Not enough resources for research!", "Araştırma için yeterli kaynak yok!" },
            { "Cannot place a farm outside the map.", "Tarla harita dışına yerleştirilemez." },
            { "There is already a farm here.", "Burada zaten bir tarla var." },
            { "Farm must be placed on open ground.", "Tarla açık araziye yerleştirilmeli." },
            { "Cannot place a farm in unexplored area.", "Keşfedilmemiş alana tarla yerleştirilemez." },

            // =================================================================
            // Doğrulayıcı mesajları (GameActionValidator)
            // =================================================================
            { "Player state not found.", "Oyuncu durumu bulunamadı." },
            { "This building does not belong to you.", "Bu bina sana ait değil." },
            { "Unknown unit type: {0}", "Bilinmeyen birim türü: {0}" },
            { "Invalid train count ({0}). Must be between 1 and {1}.", "Geçersiz eğitim sayısı ({0}). 1 ile {1} arasında olmalı." },
            { "Building construction is not finished yet.", "Bina inşaatı henüz tamamlanmadı." },
            { "{0} can only be trained at {1}.", "{0} yalnızca {1} binasında eğitilebilir." },
            { "Required building ({0}) is missing or not completed.", "Gerekli bina ({0}) yok veya tamamlanmadı." },
            { "Not enough resources! Required: {0} Wood, {1} Food, {2} Gold.", "Yeterli kaynak yok! Gerekli: {0} Odun, {1} Yiyecek, {2} Altın." },
            { "Population limit reached! ({0}/{1})", "Nüfus sınırına ulaşıldı! ({0}/{1})" },
            { "Selected worker does not belong to you.", "Seçili işçi sana ait değil." },
            { "Unknown building type: {0}", "Bilinmeyen bina türü: {0}" },
            { "Not enough resources to build! Required: {0} Wood, {1} Food, {2} Gold.", "İnşa için yeterli kaynak yok! Gerekli: {0} Odun, {1} Yiyecek, {2} Altın." },
            { "Building cannot be placed outside map bounds.", "Bina harita sınırları dışına yerleştirilemez." },
            { "Target cell ({0},{1}) is blocked for construction.", "Hedef hücre ({0},{1}) inşaata kapalı." },
            { "You cannot build in unexplored territory.", "Keşfedilmemiş bölgeye inşa edemezsin." },
            { "You can only command your own units.", "Yalnızca kendi birimlerine komut verebilirsin." },
            { "Target cell is outside map bounds.", "Hedef hücre harita sınırları dışında." },
            { "Unknown technology: {0}", "Bilinmeyen teknoloji: {0}" },
            { "{0} is already researched.", "{0} zaten araştırıldı." },
            { "Another research is already in progress.", "Zaten başka bir araştırma sürüyor." },
            { "{0} cannot be researched at {1}.", "{0}, {1} binasında araştırılamaz." },
            { "Missing prerequisite technology: {0}", "Eksik ön koşul teknolojisi: {0}" },
            { "Not enough resources for research! Required: {0} Wood, {1} Food, {2} Gold.", "Araştırma için yeterli kaynak yok! Gerekli: {0} Odun, {1} Yiyecek, {2} Altın." },
            { "Select a Worker to gather resources.", "Kaynak toplamak için bir İşçi seç." },
            { "You can only command your own workers.", "Yalnızca kendi işçilerine komut verebilirsin." },
            { "This resource node is depleted.", "Bu kaynak noktası tükendi." },
            { "You can only issue attack commands to your own units.", "Yalnızca kendi birimlerine saldırı komutu verebilirsin." },
            { "Target is already destroyed.", "Hedef zaten yok edildi." },
            { "You cannot attack your own units or buildings.", "Kendi birimlerine veya binalarına saldıramazsın." },
            { "Target is hidden in the Fog of War!", "Hedef savaş sisinin içinde gizli!" },
        };
    }
}
