<div align="center" dir="rtl">

<img src="assets/brand/logo-wordmark.svg" alt="BydShare - بث الشاشة" width="440">

# BydShare

**اعرض شاشة جوال أندرويد على شاشة سيارة BYD (DiLink) أو أي شاشة أندرويد / متصفح عبر هوتسبوت الجوال، مع التحكم باللمس والصوت.**

[![CI](https://github.com/Ahmadjarad47/bydShare/actions/workflows/ci.yml/badge.svg)](https://github.com/Ahmadjarad47/bydShare/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg)](https://dotnet.microsoft.com/)
[![Angular 22](https://img.shields.io/badge/Angular-22-DD0031.svg)](https://angular.dev/)
[![Platform: Android](https://img.shields.io/badge/platform-Android-3DDC84.svg)](https://developer.android.com/)
![Status: early release](https://img.shields.io/badge/status-early%20release-orange.svg)

[English](README.en.md) · [دليل المستخدم](docs/USER_MANUAL.ar.md) · [User manual](docs/USER_MANUAL.md) · [سجل التغييرات](CHANGELOG.md) · [المساهمة](CONTRIBUTING.md)

</div>

<div dir="rtl">

> **إصدار مبكر (v0.1.0) — ملاحظاتكم مرحَّب بها.** تنجح الاختبارات الآلية الـ 720 كلها، وجُرّب تطبيق الجوال ونسختا الويب على جوال حقيقي (Xiaomi، أندرويد 16): نحو 30 إطاراً في الثانية مع الحركة، وتأخير تشغيل نحو 50 ميلي ثانية، وانتقال بين شاشتين بلا انقطاع. أما تطبيق الشاشة الأصلي **فلم يُجرَّب بعد على شاشة سيارة حقيقية**. توقّع بعض الخشونة، و[أبلغنا بما تجده](https://github.com/Ahmadjarad47/bydShare/issues/new/choose).

## لماذا؟

متصفح كثير من شاشات السيارات بطيء، فأي بث يعتمد على المتصفح يرث المشكلة نفسها. BydShare مبني على **ترميز وفك ترميز بالعتاد (MediaCodec) في الطرفين** (نفس فلسفة scrcpy) وبروتوكول مخصص صغير فوق اتصال مباشر عبر الهوتسبوت، مع **نسخة ويب بديلة** للشاشات التي ترفض تثبيت APK.

كل شيء يتم **محلياً بين جهازيك**: بلا إنترنت ولا سحابة ولا حسابات ولا جمع بيانات.

## الميزات

- **عكس الشاشة** H.264 / HEVC بمرمّز عتادي، وفك ترميز عتادي في الشاشة.
- **التحكم باللمس** من الشاشة (نقر، ضغط مطوّل، سحب، وتكبير بإصبعين بأفضل جهد) عبر خدمة إمكانية الوصول.
- **الصوت** عبر AudioPlaybackCapture إلى AudioTrack/Web Audio (صوت توجيهات الملاحة لا يمكن التقاطه في أندرويد).
- **اتصال تلقائي:** بوابة الشبكة ثم NSD ثم آخر عنوان، إعادة محاولة دائمة، وتشغيل اختياري عند الإقلاع.
- **bitrate تكيفي** (2–20 Mbps) مع إعدادات: تلقائي / عالية / متوازنة / توفير، و**دقة** تختارها من الشاشة: تلقائي / 720p / 1080p / الأصلية.
- **تدوير تلقائي** وأوضاع عرض (ملاءمة / ملء / تمدد) مع تحويل لمس صحيح.
- **أزرار السيارة:** رجوع / الرئيسية / التطبيقات، الصوت، إدخال نص، وشريط تطبيقات سريعة (خرائط Google، Waze، يوتيوب، Spotify، الهاتف).
- **نسخة ويب** (Angular Material) يقدّمها الجوال نفسه (HTTP 27184، HTTPS 27185): WebCodecs مع بديل MSE، و**نسخة خفيفة** (`/legacy/`) تنتقل إليها متصفحات السيارات القديمة تلقائياً.
- **اعتمادية:** «الأحدث يفوز»، مهل مصافحة وصمت، اكتشاف انقطاع الرابط، استرجاع الإطار المفتاحي، بدائل لإعدادات المرمّز.
- **تشخيص:** شريط إحصاءات (الدقة، fps، Mbps، RTT، زمن فك الترميز، الإطارات المسقطة، مخزن الصوت).
- واجهات عربية (RTL) بوضعين فاتح/داكن، وتوثيق بالعربية والإنجليزية.

## كيف يعمل

```mermaid
flowchart LR
  subgraph Phone["جوال أندرويد: BydShare Phone"]
    MP["MediaProjection + VirtualDisplay"] --> ENC["مرمّز MediaCodec (H.264 / HEVC)"]
    AC["AudioPlaybackCapture"] --> SESS
    ENC --> SESS["الجلسة + كاتب الحزم"]
    ACC["خدمة إمكانية الوصول: لمس، أزرار، نص"]
    NSD["إعلان NSD + مستمع"]
  end
  SESS -- "TCP 27183" --> NATIVE["الشاشة الأصلية: فك ترميز MediaCodec، SurfaceView، AudioTrack"]
  SESS -- "WebSocket 27184 (http) / 27185 (https)" --> WEB["نسخة الويب: WebCodecs أو MSE، canvas، Web Audio"]
  NATIVE -- "لمس / أزرار / نص / فتح تطبيق" --> ACC
  WEB -- "لمس / أزرار / نص / فتح تطبيق" --> ACC
```

منطق الجلسة واحد للمستقبِلين: يُعرَض الـ WebSocket كأنه Stream عادي فتكون كل حزمة رسالة ثنائية واحدة.

**البروتوكول (النسخة 2):** `[type:1][flags:1][len:4 BE][pts_us:8 BE][payload]`

- الأنواع: Hello, Config, Video, Audio, Touch, Key, RequestKeyframe, Ping, Pong, Bye, LaunchApp, AppList, Text.
- الصوت: PCM16 ثابت 48kHz ستيريو، حزم 10ms.
- منفذ TCP للتطبيق الأصلي 27183 (خدمة NSD: `_bydshare._tcp`)، وللويب 27184 (HTTP) و27185 (HTTPS ذاتي التوقيع).
- تنفيذا C# وTypeScript مُتحقَّق منهما بايت-ببايت عبر متجهات اختبار مشتركة.

### نموذج خدمة الجوال

- **الاستماع:** خدمة أمامية خفيفة (النوع `connectedDevice`) تفتح المنافذ وتعلن عبر NSD، فتتصل السيارة *قبل* أن تبدأ البث وتُظهر إشعار «اضغط لبدء البث». لا تلتقط شيئاً.
- **البث:** بعد موافقتك على التقاط الشاشة (يسأل أندرويد في كل جلسة) تُرقّى الخدمة إلى `mediaProjection`. تبقى المشاركة والشاشة الافتراضية الوحيدة بين اتصالات الشاشة؛ وإن غابت الشاشة أكثر من المدة المحددة تُحرَّر المشاركة ويعود الجوال إلى الاستماع.

## البدء السريع

**للمستخدمين:** اقرأ **[دليل المستخدم](docs/USER_MANUAL.ar.md)** ([English](docs/USER_MANUAL.md)). باختصار: ثبّت `BydShare-Phone.apk` على الجوال، وثبّت `BydShare-Screen.apk` على شاشة السيارة أو افتح `https://<عنوان-الجوال>:27185` في متصفحها، فعّل هوتسبوت الجوال وصِل الشاشة به، ثم اضغط إشعار «اضغط لبدء البث» على الجوال.

### البناء من المصدر

المتطلبات: **.NET SDK 10.0.404** (مثبّت في `global.json`) مع workload ‏`maui-android`، وAndroid SDK (المنصة 36) وJDK 17، و**Node.js 22.22+ / 24.15+ / 26+** لتطبيق الويب.

```bash
dotnet workload install maui-android

# الاختبارات
dotnet test BydShare.sln
(cd web && npm ci && npx ng test --watch=false)

# بناء Debug
dotnet build src/BydShare.Sender -c Debug
dotnet build src/BydShare.Receiver -c Debug
(cd web && npx ng build)
```

**نسخة Release موقّعة بأمر واحد** (Windows PowerShell): `./build.ps1` يشغّل اختبارات .NET والويب، يبني الويب ويدمجه في تطبيق الجوال، يبني APK الإصدارين ويضعها في `dist/` (`BydShare-Phone.apk`، `BydShare-Screen.apk`، `web/`).

- التوقيع: متغيرات البيئة `BYDSHARE_KEYSTORE` و`BYDSHARE_KEYSTORE_PASSWORD` (و`BYDSHARE_KEY_ALIAS`، `BYDSHARE_KEY_PASSWORD`)، أو ملف `signing.props` في جذر المشروع (مُهمَل في git)، وإن لم يوجد يُنشأ مفتاح **تطوير** محلي في `.signing/` (مُهمَل في git).
- للنشر الفعلي استخدم مفتاحك الخاص ولا تضع كلمات المرور في المستودع.
- يضبط `Directory.Build.props` مسارات Android SDK وJDK على ويندوز فقط إن وُجدت ولم تكن محددة مسبقاً.

### التثبيت عبر adb

- الجوال: `adb install -r dist/BydShare-Phone.apk`
- الشاشة: `adb connect <ip>` ثم `adb install -r dist/BydShare-Screen.apk` (أو فلاشة USB ومدير الملفات).

## هيكل المشروع

```text
src/BydShare.Protocol/   ترويسة الحزم، الحمولات، أدوات الأحجام (net10.0)
src/BydShare.Core/       منطق صرف مُختبَر: BitrateController، BackoffPolicy، GestureBuilder، JitterBuffer،
                         تحويل اللمس، خادم HTTP/WebSocket، أداة شهادة TLS، أدوات الاعتمادية
src/BydShare.Sender/     «BydShare Phone»: تطبيق .NET MAUI (التقاط، ترميز، خدمة، حقن الإدخال)
src/BydShare.Receiver/   «BydShare Screen»: تطبيق .NET MAUI (فك ترميز، عرض، اتصال، إدخال)
web/                     نسخة الويب: Angular 22 + Angular Material
tests/                   مشاريع xUnit (Protocol، Core)
docs/                    دليل المستخدم (عربي وإنجليزي)
build.ps1                اختبارات + بناء + توقيع + تجميع
```

قاعدة العمارة: **كود أندرويد رفيع؛ القرارات في `BydShare.Core` / `web/src/app/core` كفئات صرفة مُختبَرة.**

## ملاحظات تصميم الأداء

هذه **أهداف تصميم وليست نتائج مقاسة** (لا توجد قياسات على أجهزة حقيقية بعد):

- ترميز وفك ترميز عتادي في الطرفين كي لا تتحمل شاشة ضعيفة العبء.
- أقل نسخ ممكن لكل إطار: مخازن مُعاد استخدامها في المسارات الساخنة.
- إعدادات منخفضة التأخير: `KEY_LATENCY`، `KEY_PRIORITY`، تحرير مخرجات فك الترميز فوراً، `TCP_NODELAY` ومخازن إرسال صغيرة.
- ضغط عكسي: تُسقَط الإطارات غير المفتاحية المتأخرة ويُطلب إطار مفتاحي، وbitrate تكيفي يتفاعل مع تراكم الطابور.
- الهدف: تأخير فيديو أقل بكثير من 100ms على رابط هوتسبوت مباشر للتطبيق الأصلي؛ ويُتوقع أن تكون نسخة الويب أبطأ.

## الاختبارات

| المجموعة | العدد | التشغيل |
|---|---|---|
| Protocol (xUnit) | 65 | `dotnet test tests/BydShare.Protocol.Tests` |
| Core (xUnit) | 311 | `dotnet test tests/BydShare.Core.Tests` |
| الويب (Vitest) | 344 | `cd web && npx ng test --watch=false` |

كود أندرويد الخاص (الخدمات، المرمّزات، إمكانية الوصول) غير مغطّى باختبارات آلية بعد.

## أفكار مستقبلية

- مزامنة الصوت والفيديو عبر PTS وتعويض الانجراف.
- تشفير الصوت (Opus) لتقليل الحزمة على الشبكات الضعيفة.
- حذف نص/تحريك المؤشر وإدخال عربي كامل عبر لوحة مفاتيح الشاشة.
- قائمة تطبيقات قابلة للتخصيص من الجوال (مع أيقوناتها).
- روابط بديلة (USB / Wi-Fi Direct) وتحمّل الفقد.
- اقتران بين الجوال والشاشة (PIN أو مفاتيح) وتشفير القناة.
- مشاركة الحافظة ونقل الملفات.
- شاشة افتراضية ثانية بدل عكس الشاشة الرئيسية.
- اختبار على أجهزة حقيقية، وقياسات أداء، واختبارات UI آلية.

## المساهمة

المساهمات مرحَّب بها: انظر [CONTRIBUTING.md](CONTRIBUTING.md) و[مدونة السلوك](CODE_OF_CONDUCT.md). تقارير التجارب على جوالات وشاشات سيارات حقيقية ذات قيمة كبيرة.

## الأمان

أي جهاز على الهوتسبوت يستطيع الوصول إلى منافذ الجوال، لذا **ضع كلمة مرور للهوتسبوت**. للإبلاغ الخاص عن ثغرة انظر [SECURITY.md](SECURITY.md).

## المطوّر

تصميم وتطوير **أحمد جراد (Ahmad Jarad)** — [@Ahmadjarad47](https://github.com/Ahmadjarad47).
للأسئلة والأفكار وتقارير التجربة: [افتح Issue](https://github.com/Ahmadjarad47/bydShare/issues/new/choose).

## الرخصة

[MIT](LICENSE)، حقوق النشر 2026 Ahmad Jarad. مكتبة [jmuxer](web/src/vendor/LICENSE-jmuxer.txt) المضمّنة تحتفظ برخصة MIT الخاصة بها.

## إخلاء مسؤولية

المشروع غير تابع لشركة BYD Company Ltd ولا مدعوم منها ولا برعايتها. BYD وDiLink علامتان تجاريتان لأصحابهما. **لا تستخدم الشاشة أو الجوال أثناء القيادة** والتزم بالقوانين المحلية. يُقدَّم «كما هو» دون أي ضمان.

</div>
