# CHAT

**Aynı yerel ağdaki Windows bilgisayarları için sohbet, dosya aktarımı ve ekran paylaşımı.**

CHAT, aynı ağdaki bilgisayarları otomatik olarak keşfeder. Bir sınıfta, atölyede veya ev ağında genel sohbete katılabilir, küçük gruplar için oda açabilir ya da tek bir kişiye mesaj gönderebilirsin. Kullanım sırasında internet bağlantısı, merkezi sunucu veya e-posta hesabı gerekmez.

[Sürümler ve indirmeler](https://github.com/ufuk2345/CHAT/releases) · [İlk kullanım](#ilk-kullanım) · [Sorun giderme](#sorun-giderme) · [Kaynak koddan derleme](#kaynak-koddan-derleme)

## Hangi dosyayı indirmeliyim?

Windows x64 için **Releases** sayfasında ilgili sürümün **Assets** bölümünü aç. İki paketten birini seçmen yeterli.

| Paket | Kullanım | Nasıl açılır? |
| --- | --- | --- |
| **CHAT Kurulum.exe** | Düzenli kullandığın bilgisayar | Kurulum sihirbazını takip et. İstersen masaüstü kısayolu oluştur. |
| **CHAT.exe** | USB bellek veya kurulum gerektirmeyen kullanım | Yazma iznin olan ayrı bir klasöre koy ve çift tıkla. |

Her iki paket de gerekli .NET çalışma ortamını içerir. GitHub’ın **Source code** arşivleri uygulamayı derlemek isteyenler içindir.

> **Ortak bilgisayar kullanıyorsan** profil ve geçmiş dosyalarının cihazda kalabileceğini unutma. Taşınabilir sürümü başkasına verirken yalnızca temiz EXE dosyasını paylaş.

## İlk kullanım

1. İki bilgisayarı birbirine erişebilen aynı yerel ağa bağla ve ikisinde de CHAT’i aç.
2. Görünen adını yazıp **Sohbete katıl** seçeneğini kullan. Diğer kişinin seni kolayca ayırt edebilmesi için farklı adlar seçin.
3. **Genel Sohbet** üzerinden kısa bir mesaj gönder. Bu alan yerel ağdaki diğer CHAT kullanıcılarına açıktır.
4. Bire bir konuşmak için **Özel mesajlar** bölümünü aç ve **Çevrimiçi** listesinden bir isim seç. Kendi adını seçersen **Kendime notlar** açılır.
5. Arayüzü tek başına denemek için **Ayarlar → Hakkında → Eğitimi başlat** yolunu izle. Eğitim örnek içerikle çalışır.

## Sohbet ve dosyalar

| İşlem | Adımlar |
| --- | --- |
| Oda oluşturma | **Odalar** başlığının yanındaki **+** simgesine bas. Odaya ad ver ve gerekiyorsa giriş parolası belirle. |
| Mesaj yanıtlama | Mesajın üzerine gel, yanıt okunu seç ve cevabını yaz. Alıntı, hangi mesaja cevap verdiğini gösterir. |
| İçerik bulma | Sağ üstteki büyüteçten arama panelini aç. Görselleri ve dosyaları filtreleyebilirsin. |
| Dosya gönderme | Dosyayı sohbet alanına sürükle veya yazı kutusunun yanındaki **+** düğmesini kullan. Dosya başına üst sınır 5 GB. |
| Not saklama | **Kendime notlar** bölümüne yazı veya dosya ekle. Dosyanın aslı taşındığında da erişmek için **Ayarlar → Dosyalar** bölümünden kopya saklamayı aç. |
| Bildirimleri yönetme | **Ayarlar → Bildirimler** altında masaüstü bildirimlerini, sesi ve sessize alınan konuşmaları düzenle. |

Dosyalar doğrudan cihazlar arasında aktarılır. Aktarım tamamlanana kadar gönderen bilgisayarı açık, dosyayı da bulunduğu konumda tut. Alınan dosyaların kaydedileceği yeri **Ayarlar → Dosyalar** üzerinden değiştirebilirsin.

## Ekran paylaşımı ve uzaktan yardım

Oda içinde veya özel konuşmada **Ekran paylaş** seçeneğini kullan. Paylaşmadan önce kişisel bilgilerin bulunduğu pencereleri kapat ve bildirimleri kontrol et.

- **Yayıncı** paylaşımı **Yayını durdur** ile herkes için sonlandırır.
- **İzleyici** görüntüyü tam ekrana veya ayrı pencereye alabilir. **İzlemeyi bırak** yalnızca o izleyicinin görüntüsünü kapatır. Özel yayında paylaşım sürüyorsa **Yayına dön** ile tekrar katılabilirsin.
- **Uzaktan yardım** ayrıca onay gerektirir ve Windows Uzaktan Yardım bileşenine bağlıdır. Aynı bilgisayardaki iki oturum arasında kullanılamaz. Yalnızca güvendiğin kişilerin isteklerini kabul et.

## Profil, görünüm ve yerel veriler

**Ayarlar → Profilim** bölümünde görünen adını, avatarını ve erişimine açık profil seçeneklerini düzenleyebilirsin. **Görünüm** bölümünden tema ve animasyon tercihlerini yönetebilirsin.

CHAT, yazılabilir olduğunda uygulama klasörünü, aksi durumda Windows hesabının `%LOCALAPPDATA%\AtolyeChat` dizinini kullanır. Ek profillerin verileri `Profiller` altında ayrı tutulur.

- **Geçmişi Windows hesabımla koru** yerel sohbet geçmişini Windows hesabına bağlar. Başka bir bilgisayara taşındığında geçmiş açılamayabilir. İndirilen dosyalar bu korumanın dışındadır.
- **Ayarlar → Dosyalar → Önbelleği temizle** yerel sohbet geçmişini ve ek önizlemelerini siler. Kendime notlar için ayrıca seçim yapabilirsin. İşlem diğer kişilerin cihazlarındaki kayıtları silmez.

> **Ağ güvenliği** — CHAT’i güvendiğin yerel ağlarda kullan. Görünen ad, karşıdaki kişinin kimliğini doğrulamaz. Oda parolası giriş kontrolü sağlar. Özel mesaj ve parola korumalı oda özellikleri uçtan uca şifreleme garantisi vermez.

## Sorun giderme

| Belirti | Kontrol edilecekler |
| --- | --- |
| Çevrimiçi listesinde yalnızca ben varım | İki cihazda da uygulamanın açık olduğunu doğrula. Misafir Wi-Fi ağları cihazlar arası iletişimi engelleyebilir. |
| Kişiler görünüyor ancak mesaj veya dosya gitmiyor | İki cihazın aynı sürümü kullandığını ve özel ağda CHAT için gelen bağlantılara izin verildiğini kontrol et. |
| Ekranda aynı pencere tekrar tekrar görünüyor | Paylaşılan ekran kendi önizlemesini yakalıyor olabilir. Önizlemeyi küçült veya başka bir ekrana taşı. |
| Uzaktan yardım açılmıyor | İki ayrı bilgisayar kullandığını ve Windows Uzaktan Yardım bileşeninin kurum politikasıyla kapatılmadığını doğrula. |
| Dosya kaydedilemiyor | İndirme klasörünün yazma iznini ve diskteki boş alanı kontrol et. |

**Ağ yöneticileri için** keşif UDP 47777 üzerinden yapılır. TCP dinleyicisi 47778 ile başlar ve birden fazla oturum için 47809’a kadar uygun bir bağlantı noktası arar. İzinleri güvenilir yerel ağla sınırla. Modemde internete port yönlendirmesi gerekmez.

## Kaynak koddan derleme

Windows x64 üzerinde .NET 9 hedefini destekleyen bir .NET SDK ve WPF geliştirme bileşenleri gerekir. İlk geri yükleme sırasında paketleri indirmek için internet bağlantısı gerekebilir.

```powershell
git clone https://github.com/ufuk2345/CHAT.git
cd CHAT
dotnet restore AtolyeChat.csproj
dotnet build AtolyeChat.csproj -c Release
dotnet run --project AtolyeChat.csproj
```

Taşınabilir tek dosya üretmek için proje klasöründe aşağıdaki komutu çalıştır.

```powershell
dotnet publish AtolyeChat.csproj -c Release -r win-x64 --self-contained true -o .\publish
```

Bu komut `publish\CHAT.exe` üretir. Kurulum sihirbazı ayrı bir paketleme adımıdır.

### Yönetici erişimi

Dağıtılan uygulamada yönetici oturumu için açılıştaki **Yönetici girişi** seçeneğini kullan. Görünen ad tek başına yetki sağlamaz. Başka bir kullanıcıya yetki verirken yönetici parolası yeniden sorulur.

Kaynak kod, dağıtımın yönetici doğrulama dosyasını içermez. Bu dosya olmadan derlediğinde normal sohbet özellikleri çalışır ve yönetici girişi kapalı kalır. Uygulama ilk açan kullanıcıya otomatik olarak yönetici yetkisi vermez.

## Hata bildirimi

[Issues](https://github.com/ufuk2345/CHAT/issues) üzerinden Windows sürümünü, kullandığın paketi, sorunu tekrarlama adımlarını ve beklediğin sonucu paylaş. Ağ sorunlarında aynı cihazdaki iki oturumu mu yoksa iki ayrı bilgisayarı mı kullandığını belirt. Ekran görüntülerindeki özel mesajları, kullanıcı bilgilerini ve ağ adreslerini gizle.
