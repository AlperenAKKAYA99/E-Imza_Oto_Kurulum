# E-İmzaTR Tek Tıkla Otomatik Kurulum Sistemi

![E-İmza Otomatik Kurulum Sistemi Tanıtım Banner](assets/screenshots/banner.png)

Gerekli **tüm 32-Bit ve 64-Bit** E-İmza sürücü, Java 8, ESYA imzalama istemcisi, Zamane zaman damgası ve sistem DLL paketlerini **256 MB sözlüklü Solid XZ/LZMA2 tekilleştirmesi ve SHA-256 bütünlük doğrulamasıyla doğrudan kendi içinde barındıran (`~223 MB`)** eksiksiz, %100 çevrimdışı, tek dosyalık modern Windows masaüstü kurulum uygulamasıdır.

> **Hemen İndir:** Son kullanıcıya yalnızca [Releases v2.2.0](https://github.com/AlperenAKKAYA99/E-Imza_Oto_Kurulum/releases/tag/v2.2.0) sayfasındaki **`E-Imza_Oto_Kurulum.exe`** dosyasını iletmeniz yeterlidir; yanında hiçbir ek dosya veya internet bağlantısı gerekmez.

---

## Ekran Görüntüleri

| Ana Kurulum Ekranı | Temiz Kurulum Modu |
| :---: | :---: |
| ![Ana Kurulum Ekranı](assets/screenshots/01-ana-ekran.png) | ![Temiz Kurulum Modu](assets/screenshots/02-temiz-kurulum.png) |
| **Kurulum Sırasında** | **Kurulum Tamamlandı** |
| ![Kurulum Sırasında](assets/screenshots/03-kurulum-sirasinda.png) | ![Kurulum Tamamlandı](assets/screenshots/04-kurulum-tamamlandi.png) |

---

## Proje Klasör Yapısı

```text
eimza oto kurulum/
├── dist/                                   # Dağıtıma hazır sıkıştırılmış tek dosya çıktı klasörü
│   ├── E-Imza_Oto_Kurulum.exe              # Eksiksiz 32+64 Bit Tam Çevrimdışı Sürüm (~223 MB)
│   └── SHA256SUMS.txt                      # SHA-256 bütünlük doğrulama özeti
├── packages/                               # Derleme sırasında EXE içine gömülen kaynak paketler
│   ├── jre/                                # Oracle Java SE 8u513 (x64 & x86)
│   ├── drivers/                            # TÜBİTAK AKİS (AKİA 6.5.6) ve Sistem DLL paketleri
│   └── clients/                            # TÜBİTAK ESYA İstemcisi (2.3.28) ve Zamane (3.1.19)
├── assets/                                 # Uygulama ikonu, kurumsal logo ve Windows UAC manifesti
│   ├── app.ico                             # Şeffaf masaüstü ikonu
│   ├── app.png                             # Kurumsal e-imza başlık logosu
│   ├── app.manifest                        # Yönetici yetkisi (UAC) ve Per-Monitor V2 DPI tanımı
│   └── screenshots/                        # Tanıtım banner'ı ve uygulama ekran görüntüleri
├── src/                                    # Modüler C# / WPF kaynak kodları
│   ├── AssemblyInfo.cs                     # PE sürüm, ürün ve telif meta verileri (v2.2.0.0)
│   ├── App.cs                              # Uygulama giriş noktası ve pencere başlatıcı
│   ├── Core/                               # Çekirdek kurulum, temizlik ve gömülü paket motorları
│   │   ├── LzmaDecoder.cs                  # Bellek içi saf C# XZ / LZMA2 akış çözücüsü
│   │   ├── EmbeddedPackageStore.cs         # Standart .NET kaynak okuyucusu (0 bayt PE Overlay) + SHA-256 doğrulama
│   │   ├── NativeSystemApi.cs              # Native advapi32/Registry API yardımcıları (sc.exe/reg.exe yok)
│   │   ├── InstallerEngine.cs              # Sıralı kurulum ve JDK 24+ uyumluluk motoru
│   │   ├── SystemCleaner.cs                # 6 aşamalı eski e-imza sistemi tam temizleme motoru
│   │   ├── SystemScanner.cs                # Mimari, servis, kurulu sürüm ve USB okuyucu tarayıcısı
│   │   └── PnpDeviceToggler.cs             # Takılı USB e-imza yazılımsal geçici ayırma/bağlama
│   ├── Models/
│   │   └── Models.cs                       # Veri modelleri, vektörel ikonlar ve tema paleti
│   └── UI/
│       ├── MainWindow.xaml                 # Son kullanıcı odaklı aydınlık WPF arayüzü
│       └── MainViewModel.cs                # MVVM durum ve etkileşim katmanı
├── tools/                                  # Derleme yardımcı araçları
│   ├── BundlePacker.cs                     # Solid XZ/LZMA2 .NET kaynak ve SHA-256 manifest üreticisi
│   ├── PeCheckSumTool.cs                   # PE Header CheckSum hesaplayıcı (imagehlp.dll)
│   ├── Imzala.bat                          # İsteğe bağlı OV/EV Code Signing imzalama betiği
│   └── GenerateIcon.ps1                    # app.png -> şeffaf app.ico üretici (ikon yoksa çalışır)
├── tests/                                  # Geliştirici test araçları
│   ├── TestMain.cs                         # Arayüzsüz (headless) kurulum motoru testi
│   └── TestDerle.bat                       # TestRunner.exe derleme betiği
├── Derle.bat                               # Tek tıkla derleme ve dist\E-Imza_Oto_Kurulum.exe üretim betiği
├── .gitignore                              # Git sürüm kontrolü hariç tutma kuralları
└── README.md                               # Proje dokümantasyonu
```

---

## Hızlı Kullanım (Son Kullanıcı Dağıtımı)

1. **`dist\E-Imza_Oto_Kurulum.exe`** dosyasını son kullanıcıya iletin ve çift tıklayarak çalıştırın *(Yönetici izni otomatik istenir)*.
2. E-İmza USB çubuğu bilgisayara takılıysa **çıkartılmasına gerek yoktur**; uygulama kurulum boyunca aygıtı yazılımsal olarak geçici ayırır (`pnputil`) ve kurulum bittiğinde otomatik bağlar.
3. Sağ alttaki **`Kurulumu Başlat`** butonuna tıklayın *(Sorunlu bir bilgisayarda eski sürümleri silip sıfırdan kurmak için üstteki **`Temiz kurulum yap`** anahtarını açmanız yeterlidir)*.
4. Tamamlandı ekranındaki **`Şimdi Yeniden Başlat`** butonuyla bilgisayarı yeniden başlatıp e-imzayı kullanmaya başlayın.

> **Not:** Çalışma zamanı kurulum raporları kullanıcının masaüstünü kirletmemek için otomatik olarak `%LOCALAPPDATA%\EImzaKurulum\Logs\Kurulum_Raporu.log` konumuna kaydedilir ve bitiş ekranındaki **Kurulum Raporunu Görüntüle** butonuyla açılabilir.

---

## Yeniden Derleme (Geliştirici)

Kaynak kodlarda veya `packages/` altındaki kurulum paketlerinde güncelleme yaptığınızda ana dizindeki **`Derle.bat`** dosyasına çift tıklamanız (veya terminalden çalıştırmanız) yeterlidir:

```bat
Derle.bat
```

Bu komut sıfır harici bağımlılıkla (Windows yerleşik `.NET Framework 4.x csc.exe` kullanarak) uygulamayı derler ve `packages/` altındaki tüm paketleri gömerek güncel **`dist\E-Imza_Oto_Kurulum.exe`** dosyasını üretir.

---

## Teknik Mimari Notları

- **Temiz Kurulum (`SystemCleaner`):** Açık `AKİA`, `ESYAClient`, `Zamane` süreçlerini ve servislerini durdurur; `install4j` kaldırıcıları Java 8'e ihtiyaç duyduğu için önce Zamane, ESYA ve AKİS'i, ardından eski Java 6/7/8 JRE sürümlerini kaldırır *(geliştirici `JDK` sürümlerine kesinlikle dokunmaz)*. Son olarak `Program Files` kalıntılarını, `System32`/`SysWOW64` altındaki eski e-imza DLL'lerini ve kullanıcı `.akis`/`.esya`/`.zamane` önbelleklerini temizler.
- **JDK 24+ Gözetimsiz Kurulum Uyumluluğu:** `install4j 8.x` kurulumcularının JDK 24+ (JEP 486) üzerinde `Policy.setPolicy()` hatasıyla çökmesini önlemek için kurulum süresince `HKLM\SOFTWARE\JavaSoft\JDK` kaydı geçici yedeklenip bastırılır, JRE 8 `PATH` junction shim devreye alınır ve işlem sonunda tüm kayıtlar otomatik geri yüklenir.
- **PE Başlığı Korumalı Sistem DLL Kurulumu:** `E-imzatr_Windows.zip` içindeki 64-bit `AkisMd.dll` -> `System32`, 32-bit `akisp11.dll`, `esyajni.dll`, `pkcs11wrapper.dll` -> `SysWOW64` (ve varsa 32-bit JRE `bin`) dizinlerine mimari doğrulamasıyla yerleştirilir.
