'use strict';
// PhoneBox interface translations for choosing which OBS mixer sources to show (#2685).
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "tr": {"catalog":{"Sources to show (one name per line; empty = all)":"Gösterilecek kaynaklar (her satıra bir ad; boş = tümü)"},"panel":{"None of the chosen OBS inputs are available":"Seçilen OBS girişlerinin hiçbiri yok"}},
  "de": {"catalog":{"Sources to show (one name per line; empty = all)":"Anzuzeigende Quellen (ein Name pro Zeile; leer = alle)"},"panel":{"None of the chosen OBS inputs are available":"Keine der gewählten OBS-Eingänge ist verfügbar"}},
  "fr": {"catalog":{"Sources to show (one name per line; empty = all)":"Sources à afficher (un nom par ligne ; vide = toutes)"},"panel":{"None of the chosen OBS inputs are available":"Aucune des entrées OBS choisies n'est disponible"}},
  "es": {"catalog":{"Sources to show (one name per line; empty = all)":"Fuentes a mostrar (un nombre por línea; vacío = todas)"},"panel":{"None of the chosen OBS inputs are available":"Ninguna de las entradas de OBS elegidas está disponible"}},
  "it": {"catalog":{"Sources to show (one name per line; empty = all)":"Sorgenti da mostrare (un nome per riga; vuoto = tutte)"},"panel":{"None of the chosen OBS inputs are available":"Nessuno degli ingressi OBS scelti è disponibile"}},
  "pt": {"catalog":{"Sources to show (one name per line; empty = all)":"Fontes a mostrar (um nome por linha; vazio = todas)"},"panel":{"None of the chosen OBS inputs are available":"Nenhuma das entradas OBS escolhidas está disponível"}},
  "pt-BR": {"catalog":{"Sources to show (one name per line; empty = all)":"Fontes a mostrar (um nome por linha; vazio = todas)"},"panel":{"None of the chosen OBS inputs are available":"Nenhuma das entradas do OBS escolhidas está disponível"}},
  "ro": {"catalog":{"Sources to show (one name per line; empty = all)":"Surse de afișat (un nume pe rând; gol = toate)"},"panel":{"None of the chosen OBS inputs are available":"Niciuna dintre intrările OBS alese nu este disponibilă"}},
  "nl": {"catalog":{"Sources to show (one name per line; empty = all)":"Te tonen bronnen (één naam per regel; leeg = alle)"},"panel":{"None of the chosen OBS inputs are available":"Geen van de gekozen OBS-ingangen is beschikbaar"}},
  "pl": {"catalog":{"Sources to show (one name per line; empty = all)":"Źródła do pokazania (jedna nazwa na wiersz; puste = wszystkie)"},"panel":{"None of the chosen OBS inputs are available":"Żadne z wybranych wejść OBS nie jest dostępne"}},
  "ru": {"catalog":{"Sources to show (one name per line; empty = all)":"Показывать источники (по одному имени в строке; пусто = все)"},"panel":{"None of the chosen OBS inputs are available":"Ни один из выбранных входов OBS не доступен"}},
  "el": {"catalog":{"Sources to show (one name per line; empty = all)":"Πηγές προς εμφάνιση (ένα όνομα ανά γραμμή· κενό = όλες)"},"panel":{"None of the chosen OBS inputs are available":"Καμία από τις επιλεγμένες εισόδους του OBS δεν είναι διαθέσιμη"}},
  "vi": {"catalog":{"Sources to show (one name per line; empty = all)":"Nguồn cần hiện (mỗi dòng một tên; để trống = tất cả)"},"panel":{"None of the chosen OBS inputs are available":"Các đầu vào OBS đã chọn đều không khả dụng"}},
  "zh": {"catalog":{"Sources to show (one name per line; empty = all)":"要显示的来源（每行一个名称；留空 = 全部）"},"panel":{"None of the chosen OBS inputs are available":"所选的 OBS 输入都不可用"}},
  "ja": {"catalog":{"Sources to show (one name per line; empty = all)":"表示するソース（1 行に 1 つ；空 = すべて）"},"panel":{"None of the chosen OBS inputs are available":"選んだ OBS 入力はどれも見つかりません"}},
  "ko": {"catalog":{"Sources to show (one name per line; empty = all)":"표시할 소스(한 줄에 하나, 비우면 모두)"},"panel":{"None of the chosen OBS inputs are available":"선택한 OBS 입력을 사용할 수 없습니다"}},
  "id": {"catalog":{"Sources to show (one name per line; empty = all)":"Sumber yang ditampilkan (satu nama per baris; kosong = semua)"},"panel":{"None of the chosen OBS inputs are available":"Tidak ada masukan OBS yang dipilih yang tersedia"}},
  "th": {"catalog":{"Sources to show (one name per line; empty = all)":"แหล่งที่จะแสดง (หนึ่งชื่อต่อบรรทัด; ว่าง = ทั้งหมด)"},"panel":{"None of the chosen OBS inputs are available":"อินพุต OBS ที่เลือกไว้ใช้งานไม่ได้"}},
  "uk": {"catalog":{"Sources to show (one name per line; empty = all)":"Джерела для показу (одне ім'я на рядок; порожньо = усі)"},"panel":{"None of the chosen OBS inputs are available":"Жоден із вибраних входів OBS не доступний"}},
  "hi": {"catalog":{"Sources to show (one name per line; empty = all)":"दिखाने वाले स्रोत (हर पंक्ति में एक नाम; खाली = सभी)"},"panel":{"None of the chosen OBS inputs are available":"चुने गए OBS इनपुट में से कोई उपलब्ध नहीं है"}},
  "cs": {"catalog":{"Sources to show (one name per line; empty = all)":"Zdroje k zobrazení (jeden název na řádek; prázdné = všechny)"},"panel":{"None of the chosen OBS inputs are available":"Žádný z vybraných vstupů OBS není k dispozici"}},
  "ar": {"catalog":{"Sources to show (one name per line; empty = all)":"المصادر المعروضة (اسم في كل سطر؛ فارغ = الكل)"},"panel":{"None of the chosen OBS inputs are available":"لا يتوفر أي من مداخل OBS المختارة"}},
  "fa": {"catalog":{"Sources to show (one name per line; empty = all)":"منابع برای نمایش (یک نام در هر خط؛ خالی = همه)"},"panel":{"None of the chosen OBS inputs are available":"هیچ‌یک از ورودی‌های انتخاب‌شده OBS موجود نیست"}},
  "zh-Hant": {"catalog":{"Sources to show (one name per line; empty = all)":"要顯示的來源（每行一個名稱；留空 = 全部）"},"panel":{"None of the chosen OBS inputs are available":"所選的 OBS 輸入都無法使用"}}
}));
