# PES13 Arena Launcher — راهنمای فارسی

**PES13 Arena یک محصول مستقل است و محصول رسمی Konami یا ThirteenServer نیست.**

لانچر ویندوزی برای Pro Evolution Soccer 2013 (PC) با رابط دو زبانه (دری/فارسی و انگلیسی)، تم تیره و روشن، و بررسی امن Patch 1.04.

## وضعیت این نسخه (2.1.0)
- سورس کامل و پروژه Visual Studio آماده است.
- **این نسخه روی Windows کامپایل و اجرا نشده است**، چون محیط ساخت آن Windows نداشت. روش ساخت زیر است. اگر هنگام ساخت خطایی دیدید، متن خطا را بفرستید تا رفع شود. جزئیات در `TEST-REPORT.md`.

## ساخت
نیازها: Windows 10/11، [.NET SDK 8](https://dotnet.microsoft.com/download)، اینترنت برای دانلود بسته‌های NuGet در اولین ساخت.

```powershell
cd PES13Arena
.\build\build.ps1
```
خروجی در پوشه `dist\`:
- `PES13Arena.exe` — فایل اجرایی (به .NET Framework 4.8 نیاز دارد که در Windows 10/11 از قبل نصب است)
- `PES13Arena-2.1.0-Portable.zip` — نسخه Portable (تنظیمات و گزارش‌ها کنار EXE، در پوشه `data`)
- `SHA256SUMS.txt`

گزینه‌ها: `-SkipTests` (بدون خودآزمون)، `-PfxPath مسیر.pfx` (امضای دیجیتال؛ رمز را در متغیر `PES13_PFX_PASSWORD` بگذارید).
در Visual Studio 2022 هم می‌توانید `PES13Arena.sln` را باز و Release بسازید.
بدون امضای معتبر، SmartScreen هنگام دانلود عمومی هشدار می‌دهد. این هشدار با دستکاری تنظیمات امنیتی دور زده نمی‌شود.

## تنظیم داده‌های واقعی: `arena.config.json`
لانچر هیچ آدرس، هش یا اطلاعات سروری را از خودش نمی‌سازد. این فایل کنار EXE است (یا در `%APPDATA%\PES13Arena`). تا پر نشود، بخش مربوط خاموش یا «تنظیم نشده» نمایش داده می‌شود.

| فیلد | کاربرد |
|---|---|
| `officialWebsiteUrl`، `connectionGuideUrl` | دکمه‌های وب‌سایت رسمی و راهنما (فقط HTTPS) |
| `serverStatusUrl` یا `serverHost` + `serverPort` | بررسی وضعیت ThirteenServer |
| `hostsEntries` | ورودی‌های لازم Hosts (`ip` و `host`) برای مقایسه و کپی |
| `launcherUpdateUrl` | JSON به شکل `{"version":"2.1.0","downloadPageUrl":"https://..."}` |
| `patch.packages` | فایل Patch: `installType` (retail/digital/any)، `url` (HTTPS)، `sha256`، `sizeBytes`، `format` (zip/exe)، `installerArgs` |
| `patch.patchedExeSha256` / `unpatchedExeSha256` | هش pes2013.exe برای تشخیص نسخه |
| `patch.sourcePageUrl` | لینک منبع اصلی، وقتی توزیع مستقیم ممکن نیست |

بدون `patch.packages` معتبر، دکمه UPDATE TO PATCH 1.04 غیرفعال می‌ماند و دلیلش نوشته می‌شود.

## رفتار Patch
بررسی دیسک و فضا ← دانلود فقط HTTPS ← بررسی حجم و SHA256 (در صورت اختلاف فایل حذف می‌شود) ← **تأیید شما** ← پشتیبان‌گیری ← نصب (UAC در صورت نیاز) ← بررسی دوباره. اگر نصب وسط راه شکست بخورد، فایل‌ها از پشتیبان برمی‌گردند. پشتیبان‌ها در `%APPDATA%\PES13Arena\backups` هستند و دکمه «بازگردانی آخرین پشتیبان» دارد.
- لانچر خودش pes2013.exe را دست‌کاری نمی‌کند. فقط فایل Patch تأییدشده با هش، همان کاری را می‌کند که Patch می‌کند.
- نوع نصب (Retail/Digital) به‌صورت مطمئن قابل تشخیص نیست؛ لانچر از شما می‌پرسد.
- «بازی من از قبل Patch دارد» فقط اعلام شماست و در تنظیمات با برچسب «تأیید شما» ثبت می‌شود.

## Hosts
لانچر فایل Hosts را خودش نمی‌نویسد. فقط وضعیت را می‌سنجد، خطوط لازم را کپی می‌کند، پشتیبان می‌گیرد و Notepad را با اجازه مدیر باز می‌کند تا خودتان ذخیره کنید.

## حریم خصوصی و امنیت
هیچ داده شخصی جمع یا ارسال نمی‌شود. فقط درخواست‌های HTTPS به آدرس‌های داخل فایل تنظیمات انجام می‌شود. گزارش خطا در `%APPDATA%\PES13Arena\logs` است و نام کاربری ویندوز از آن حذف می‌شود.

## فونت
Vazirmatn Bold داخل EXE قرار دارد (مجوز SIL OFL 1.1، فایل `THIRD-PARTY-NOTICES.txt`)، پس نصب جدا لازم نیست. چون فقط وزن Bold همراه است، سلسله‌مراتب متن با اندازه و رنگ ساخته شده است.

## ساختار پوشه‌ها
`src/PES13Arena.Core` منطق بدون UI · `src/PES13Arena.App` رابط WPF · `tests/PES13Arena.SelfTest` خودآزمون · `tools/check_resources.py` بررسی ایستا · `build/build.ps1` ساخت.
