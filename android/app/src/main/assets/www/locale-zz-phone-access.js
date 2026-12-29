// PhoneBox interface translations for Settings › Phones › Disconnect and Allow (#1376). See docs/DEVELOPMENT.md for the
// locale checks. Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "s.phones.notLock": "This choice is about layout, not access: every connected phone can use everything PhoneBox offers its phones. Disconnect a phone you no longer trust. For a screen that others can reach, pair a browser as view only.",
      "s.phones.usbBlockNotSaved": "Phone disconnected, but its USB block could not be saved: after the agent restarts, its USB key is accepted again",
      "s.phones.disconnect": "Disconnect",
      "s.phones.disconnectConfirm": "Disconnect this phone and block it from connecting again until you allow it?\n\nThis also changes the Wi-Fi key: every other phone on Wi-Fi will need to pair again.",
      "s.phones.disconnected": "Phone disconnected",
      "s.phones.allowed": "Phone allowed to reconnect",
      "s.phones.actionFailed": "Action failed",
      "s.phones.blockedTitle": "Disconnected phones",
      "s.phones.blockedHint": "Blocked from connecting until allowed again.",
      "s.phones.allow": "Allow"
    }
  },
  "tr": {
    "strings": {
      "s.phones.notLock": "Bu seçim düzenle ilgilidir, yetkiyle değil: bağlı her telefon, PhoneBox'ın telefonlara sunduğu her şeyi kullanabilir. Artık güvenmediğiniz telefonun bağlantısını kesin. Başkalarının erişebileceği bir ekran için bir tarayıcıyı yalnızca görüntüleme olarak eşleştirin.",
      "s.phones.usbBlockNotSaved": "Telefonun bağlantısı kesildi, ancak USB engeli kaydedilemedi: ajan yeniden başladıktan sonra USB anahtarı yeniden kabul edilir",
      "s.phones.disconnect": "Bağlantıyı kes",
      "s.phones.disconnectConfirm": "Bu telefonun bağlantısı kesilsin ve siz izin verene kadar yeniden bağlanması engellensin mi?\n\nBu, Wi-Fi anahtarını da değiştirir: Wi-Fi üzerindeki diğer tüm telefonların yeniden eşlenmesi gerekir.",
      "s.phones.disconnected": "Telefonun bağlantısı kesildi",
      "s.phones.allowed": "Telefonun yeniden bağlanmasına izin verildi",
      "s.phones.actionFailed": "İşlem başarısız oldu",
      "s.phones.blockedTitle": "Bağlantısı kesilen telefonlar",
      "s.phones.blockedHint": "Yeniden izin verilene kadar bağlanması engellendi.",
      "s.phones.allow": "İzin ver"
    }
  },
  "de": {
    "strings": {
      "s.phones.notLock": "Diese Auswahl betrifft die Anordnung, nicht den Zugriff: Jedes verbundene Telefon kann alles nutzen, was PhoneBox Telefonen anbietet. Trenne ein Telefon, dem du nicht mehr vertraust. Für einen Bildschirm, den andere erreichen, kopple einen Browser nur zum Ansehen.",
      "s.phones.usbBlockNotSaved": "Telefon getrennt, aber seine USB-Sperre konnte nicht gespeichert werden: Nach einem Neustart des Agents wird sein USB-Schlüssel wieder angenommen",
      "s.phones.disconnect": "Trennen",
      "s.phones.disconnectConfirm": "Dieses Telefon trennen und erneute Verbindungen blockieren, bis du es wieder erlaubst?\n\nDabei ändert sich auch der WLAN-Schlüssel: Alle anderen Telefone im WLAN müssen neu gekoppelt werden.",
      "s.phones.disconnected": "Telefon getrennt",
      "s.phones.allowed": "Telefon darf sich wieder verbinden",
      "s.phones.actionFailed": "Aktion fehlgeschlagen",
      "s.phones.blockedTitle": "Getrennte Telefone",
      "s.phones.blockedHint": "Blockiert, bis es wieder erlaubt wird.",
      "s.phones.allow": "Erlauben"
    }
  },
  "fr": {
    "strings": {
      "s.phones.notLock": "Ce choix concerne la disposition, pas les droits : chaque téléphone connecté peut utiliser tout ce que PhoneBox propose aux téléphones. Déconnectez un téléphone en qui vous n’avez plus confiance. Pour un écran accessible à d’autres, associez un navigateur en lecture seule.",
      "s.phones.usbBlockNotSaved": "Téléphone déconnecté, mais son blocage USB n’a pas pu être enregistré : après le redémarrage de l’agent, sa clé de connexion USB est de nouveau acceptée",
      "s.phones.disconnect": "Déconnecter",
      "s.phones.disconnectConfirm": "Déconnecter ce téléphone et l’empêcher de se reconnecter jusqu’à ce que vous l’autorisiez ?\n\nCela change aussi la clé Wi-Fi : tous les autres téléphones en Wi-Fi devront être jumelés à nouveau.",
      "s.phones.disconnected": "Téléphone déconnecté",
      "s.phones.allowed": "Téléphone autorisé à se reconnecter",
      "s.phones.actionFailed": "Échec de l’action",
      "s.phones.blockedTitle": "Téléphones déconnectés",
      "s.phones.blockedHint": "Bloqué jusqu’à une nouvelle autorisation.",
      "s.phones.allow": "Autoriser"
    }
  },
  "es": {
    "strings": {
      "s.phones.notLock": "Esta elección es de diseño, no de permisos: cualquier teléfono conectado puede usar todo lo que PhoneBox ofrece a los teléfonos. Desconecta un teléfono en el que ya no confíes. Para una pantalla al alcance de otros, vincula un navegador de solo visualización.",
      "s.phones.usbBlockNotSaved": "Teléfono desconectado, pero no se pudo guardar su bloqueo USB: tras reiniciar el agente, su clave USB se acepta de nuevo",
      "s.phones.disconnect": "Desconectar",
      "s.phones.disconnectConfirm": "¿Desconectar este teléfono y bloquear que vuelva a conectarse hasta que lo permitas?\n\nEsto también cambia la clave Wi-Fi: todos los demás teléfonos por Wi-Fi tendrán que emparejarse de nuevo.",
      "s.phones.disconnected": "Teléfono desconectado",
      "s.phones.allowed": "Teléfono autorizado a reconectarse",
      "s.phones.actionFailed": "La acción falló",
      "s.phones.blockedTitle": "Teléfonos desconectados",
      "s.phones.blockedHint": "Bloqueado hasta que se vuelva a permitir.",
      "s.phones.allow": "Permitir"
    }
  },
  "it": {
    "strings": {
      "s.phones.notLock": "Questa scelta riguarda la disposizione, non i permessi: ogni telefono connesso può usare tutto ciò che PhoneBox offre ai telefoni. Disconnetti un telefono di cui non ti fidi più. Per uno schermo raggiungibile da altri, associa un browser in sola visualizzazione.",
      "s.phones.usbBlockNotSaved": "Telefono disconnesso, ma non è stato possibile salvare il suo blocco USB: dopo il riavvio dell’agente, la sua chiave USB viene di nuovo accettata",
      "s.phones.disconnect": "Disconnetti",
      "s.phones.disconnectConfirm": "Disconnettere questo telefono e impedirgli di ricollegarsi finché non lo consenti?\n\nCambia anche la chiave Wi-Fi: tutti gli altri telefoni in Wi-Fi dovranno essere abbinati di nuovo.",
      "s.phones.disconnected": "Telefono disconnesso",
      "s.phones.allowed": "Il telefono può ricollegarsi",
      "s.phones.actionFailed": "Azione non riuscita",
      "s.phones.blockedTitle": "Telefoni disconnessi",
      "s.phones.blockedHint": "Bloccato finché non viene consentito di nuovo.",
      "s.phones.allow": "Consenti"
    }
  },
  "pt": {
    "strings": {
      "s.phones.notLock": "Esta escolha é de disposição, não de permissões: qualquer telefone ligado pode usar tudo o que o PhoneBox oferece aos telefones. Desligue um telefone em que já não confia. Para um ecrã ao alcance de outros, emparelhe um navegador só para visualização.",
      "s.phones.usbBlockNotSaved": "Telefone desligado, mas não foi possível guardar o bloqueio USB: depois de o agente reiniciar, a sua chave USB volta a ser aceite",
      "s.phones.disconnect": "Desligar",
      "s.phones.disconnectConfirm": "Desligar este telemóvel e impedir que volte a ligar-se até que o permita?\n\nIsto também muda a chave Wi-Fi: todos os outros telemóveis em Wi-Fi terão de ser emparelhados de novo.",
      "s.phones.disconnected": "Telemóvel desligado",
      "s.phones.allowed": "Telemóvel autorizado a voltar a ligar-se",
      "s.phones.actionFailed": "A ação falhou",
      "s.phones.blockedTitle": "Telemóveis desligados",
      "s.phones.blockedHint": "Bloqueado até ser permitido novamente.",
      "s.phones.allow": "Permitir"
    }
  },
  "pt-BR": {
    "strings": {
      "s.phones.notLock": "Esta escolha é de layout, não de permissões: qualquer telefone conectado pode usar tudo o que o PhoneBox oferece aos telefones. Desconecte um telefone em que você não confia mais. Para uma tela ao alcance de outras pessoas, pareie um navegador somente para visualização.",
      "s.phones.usbBlockNotSaved": "Telefone desconectado, mas não foi possível salvar o bloqueio USB: depois que o agente reiniciar, a chave USB dele volta a ser aceita",
      "s.phones.disconnect": "Desconectar",
      "s.phones.disconnectConfirm": "Desconectar este celular e impedir que ele se conecte de novo até você permitir?\n\nIsso também muda a chave do Wi-Fi: todos os outros celulares no Wi-Fi precisarão ser pareados de novo.",
      "s.phones.disconnected": "Celular desconectado",
      "s.phones.allowed": "Celular autorizado a se reconectar",
      "s.phones.actionFailed": "A ação falhou",
      "s.phones.blockedTitle": "Celulares desconectados",
      "s.phones.blockedHint": "Bloqueado até ser permitido de novo.",
      "s.phones.allow": "Permitir"
    }
  },
  "ro": {
    "strings": {
      "s.phones.notLock": "Această alegere ține de aspect, nu de drepturi: orice telefon conectat poate folosi tot ce oferă PhoneBox telefoanelor. Deconectează un telefon în care nu mai ai încredere. Pentru un ecran la care ajung și alții, asociază un browser doar pentru vizualizare.",
      "s.phones.usbBlockNotSaved": "Telefon deconectat, dar blocarea USB nu a putut fi salvată: după repornirea agentului, cheia sa USB este acceptată din nou",
      "s.phones.disconnect": "Deconectează",
      "s.phones.disconnectConfirm": "Deconectezi acest telefon și îl blochezi până când îl permiți din nou?\n\nAceasta schimbă și cheia Wi-Fi: toate celelalte telefoane pe Wi-Fi vor trebui asociate din nou.",
      "s.phones.disconnected": "Telefon deconectat",
      "s.phones.allowed": "Telefonul se poate reconecta",
      "s.phones.actionFailed": "Acțiunea a eșuat",
      "s.phones.blockedTitle": "Telefoane deconectate",
      "s.phones.blockedHint": "Blocat până când este permis din nou.",
      "s.phones.allow": "Permite"
    }
  },
  "nl": {
    "strings": {
      "s.phones.notLock": "Deze keuze gaat over de indeling, niet over toegang: elke verbonden telefoon kan alles gebruiken wat PhoneBox telefoons biedt. Verbreek de verbinding met een telefoon die je niet meer vertrouwt. Koppel voor een scherm waar anderen bij kunnen een browser als alleen bekijken.",
      "s.phones.usbBlockNotSaved": "Telefoon losgekoppeld, maar de USB-blokkering kon niet worden opgeslagen: na een herstart van de agent wordt de USB-sleutel weer geaccepteerd",
      "s.phones.disconnect": "Loskoppelen",
      "s.phones.disconnectConfirm": "Deze telefoon loskoppelen en blokkeren tot je hem weer toestaat?\n\nDit verandert ook de wifi-sleutel: alle andere telefoons via wifi moeten opnieuw koppelen.",
      "s.phones.disconnected": "Telefoon losgekoppeld",
      "s.phones.allowed": "Telefoon mag weer verbinden",
      "s.phones.actionFailed": "Actie mislukt",
      "s.phones.blockedTitle": "Losgekoppelde telefoons",
      "s.phones.blockedHint": "Geblokkeerd tot hij weer wordt toegestaan.",
      "s.phones.allow": "Toestaan"
    }
  },
  "pl": {
    "strings": {
      "s.phones.notLock": "Ten wybór dotyczy układu, a nie uprawnień: każdy połączony telefon może używać wszystkiego, co PhoneBox udostępnia telefonom. Rozłącz telefon, któremu już nie ufasz. Dla ekranu dostępnego dla innych sparuj przeglądarkę tylko do podglądu.",
      "s.phones.usbBlockNotSaved": "Telefon odłączony, ale nie udało się zapisać blokady USB: po ponownym uruchomieniu agenta jego klucz USB znów zostanie przyjęty",
      "s.phones.disconnect": "Rozłącz",
      "s.phones.disconnectConfirm": "Rozłączyć ten telefon i blokować ponowne połączenie, dopóki na nie nie zezwolisz?\n\nZmienia to też klucz Wi-Fi: wszystkie inne telefony w Wi-Fi trzeba będzie sparować ponownie.",
      "s.phones.disconnected": "Telefon rozłączony",
      "s.phones.allowed": "Telefon może połączyć się ponownie",
      "s.phones.actionFailed": "Działanie nie powiodło się",
      "s.phones.blockedTitle": "Rozłączone telefony",
      "s.phones.blockedHint": "Zablokowany, dopóki nie zostanie ponownie dopuszczony.",
      "s.phones.allow": "Zezwól"
    }
  },
  "ru": {
    "strings": {
      "s.phones.notLock": "Этот выбор касается расположения, а не прав: любой подключённый телефон может пользоваться всем, что PhoneBox предоставляет телефонам. Отключите телефон, которому больше не доверяете. Для экрана, доступного другим, подключите браузер только для просмотра.",
      "s.phones.usbBlockNotSaved": "Телефон отключён, но его блокировку USB не удалось сохранить: после перезапуска агента его USB-ключ снова будет принят",
      "s.phones.disconnect": "Отключить",
      "s.phones.disconnectConfirm": "Отключить этот телефон и запретить ему подключаться, пока вы не разрешите?\n\nЭто также меняет ключ Wi-Fi: все остальные телефоны по Wi-Fi нужно будет связать заново.",
      "s.phones.disconnected": "Телефон отключён",
      "s.phones.allowed": "Телефону разрешено подключиться снова",
      "s.phones.actionFailed": "Не удалось выполнить действие",
      "s.phones.blockedTitle": "Отключённые телефоны",
      "s.phones.blockedHint": "Подключение запрещено, пока не будет разрешено снова.",
      "s.phones.allow": "Разрешить"
    }
  },
  "el": {
    "strings": {
      "s.phones.notLock": "Η επιλογή αυτή αφορά τη διάταξη, όχι τα δικαιώματα: κάθε συνδεδεμένο τηλέφωνο μπορεί να χρησιμοποιεί όλα όσα προσφέρει το PhoneBox στα τηλέφωνα. Αποσύνδεσε ένα τηλέφωνο που δεν εμπιστεύεσαι πια. Για μια οθόνη που φτάνουν και άλλοι, σύζευξε ένα πρόγραμμα περιήγησης μόνο για προβολή.",
      "s.phones.usbBlockNotSaved": "Το τηλέφωνο αποσυνδέθηκε, αλλά ο αποκλεισμός USB δεν αποθηκεύτηκε: μετά την επανεκκίνηση του agent, το κλειδί USB του γίνεται ξανά δεκτό",
      "s.phones.disconnect": "Αποσύνδεση",
      "s.phones.disconnectConfirm": "Αποσύνδεση αυτού του τηλεφώνου και αποκλεισμός νέας σύνδεσης μέχρι να το επιτρέψετε;\n\nΑυτό αλλάζει επίσης το κλειδί Wi-Fi: όλα τα άλλα τηλέφωνα στο Wi-Fi θα πρέπει να συζευχθούν ξανά.",
      "s.phones.disconnected": "Το τηλέφωνο αποσυνδέθηκε",
      "s.phones.allowed": "Επιτρέπεται ξανά η σύνδεση του τηλεφώνου",
      "s.phones.actionFailed": "Η ενέργεια απέτυχε",
      "s.phones.blockedTitle": "Αποσυνδεδεμένα τηλέφωνα",
      "s.phones.blockedHint": "Αποκλεισμένο μέχρι να επιτραπεί ξανά.",
      "s.phones.allow": "Να επιτρέπεται"
    }
  },
  "vi": {
    "strings": {
      "s.phones.notLock": "Lựa chọn này là về bố cục, không phải quyền truy cập: mọi điện thoại đã kết nối đều dùng được tất cả những gì PhoneBox cung cấp cho điện thoại. Hãy ngắt kết nối điện thoại mà bạn không còn tin tưởng. Với màn hình mà người khác có thể chạm tới, hãy ghép nối một trình duyệt chỉ xem.",
      "s.phones.usbBlockNotSaved": "Đã ngắt kết nối điện thoại, nhưng không lưu được lệnh chặn USB: sau khi agent khởi động lại, khóa USB của nó sẽ được chấp nhận lại",
      "s.phones.disconnect": "Ngắt kết nối",
      "s.phones.disconnectConfirm": "Ngắt kết nối điện thoại này và chặn nó kết nối lại cho đến khi bạn cho phép?\n\nThao tác này cũng đổi khóa Wi-Fi: mọi điện thoại khác qua Wi-Fi sẽ phải ghép nối lại.",
      "s.phones.disconnected": "Đã ngắt kết nối điện thoại",
      "s.phones.allowed": "Đã cho phép điện thoại kết nối lại",
      "s.phones.actionFailed": "Thao tác thất bại",
      "s.phones.blockedTitle": "Điện thoại đã ngắt kết nối",
      "s.phones.blockedHint": "Bị chặn kết nối cho đến khi được cho phép lại.",
      "s.phones.allow": "Cho phép"
    }
  },
  "zh": {
    "strings": {
      "s.phones.notLock": "此选择只影响布局，不影响权限：每部已连接的手机都可以使用 PhoneBox 提供给手机的全部功能。请断开不再信任的手机。对于他人可以接触到的屏幕，请以仅查看方式配对浏览器。",
      "s.phones.usbBlockNotSaved": "手机已断开，但无法保存其 USB 屏蔽：代理重启后，其 USB 密钥将再次被接受",
      "s.phones.disconnect": "断开连接",
      "s.phones.disconnectConfirm": "断开这部手机，并在你允许之前阻止它再次连接？\n\n这也会更换 Wi-Fi 密钥：所有其他通过 Wi-Fi 连接的手机都需要重新配对。",
      "s.phones.disconnected": "手机已断开连接",
      "s.phones.allowed": "已允许手机重新连接",
      "s.phones.actionFailed": "操作失败",
      "s.phones.blockedTitle": "已断开的手机",
      "s.phones.blockedHint": "在再次允许之前禁止连接。",
      "s.phones.allow": "允许"
    }
  },
  "ja": {
    "strings": {
      "s.phones.notLock": "この選択は配置に関するもので、アクセス権ではありません。接続されたスマートフォンはどれも、PhoneBox がスマートフォンに提供するすべての機能を使えます。信頼できなくなったスマートフォンは切断してください。他の人が触れられる画面には、表示専用でブラウザーをペアリングしてください。",
      "s.phones.usbBlockNotSaved": "電話を切断しましたが、USB のブロックを保存できませんでした。エージェントの再起動後、その USB キーは再び受け入れられます",
      "s.phones.disconnect": "切断",
      "s.phones.disconnectConfirm": "このスマートフォンを切断し、許可するまで再接続をブロックしますか？\n\nWi-Fi キーも変更されます。Wi-Fi でつながっている他のすべてのスマートフォンは再ペアリングが必要です。",
      "s.phones.disconnected": "スマートフォンを切断しました",
      "s.phones.allowed": "スマートフォンの再接続を許可しました",
      "s.phones.actionFailed": "操作に失敗しました",
      "s.phones.blockedTitle": "切断したスマートフォン",
      "s.phones.blockedHint": "再び許可されるまで接続をブロックします。",
      "s.phones.allow": "許可"
    }
  },
  "ko": {
    "strings": {
      "s.phones.notLock": "이 선택은 배치에 관한 것이며 권한이 아닙니다. 연결된 휴대전화는 모두 PhoneBox가 휴대전화에 제공하는 모든 기능을 사용할 수 있습니다. 더 이상 신뢰하지 않는 휴대전화는 연결을 끊으세요. 다른 사람이 만질 수 있는 화면에는 보기 전용으로 브라우저를 페어링하세요.",
      "s.phones.usbBlockNotSaved": "핸드폰 연결을 끊었지만 USB 차단을 저장하지 못했습니다. 에이전트를 다시 시작하면 USB 키가 다시 허용됩니다",
      "s.phones.disconnect": "연결 끊기",
      "s.phones.disconnectConfirm": "이 핸드폰의 연결을 끊고 다시 허용할 때까지 연결을 차단할까요?\n\nWi-Fi 키도 바뀝니다. Wi-Fi로 연결된 다른 모든 핸드폰은 다시 페어링해야 합니다.",
      "s.phones.disconnected": "핸드폰 연결을 끊었습니다",
      "s.phones.allowed": "핸드폰의 재연결을 허용했습니다",
      "s.phones.actionFailed": "작업에 실패했습니다",
      "s.phones.blockedTitle": "연결을 끊은 핸드폰",
      "s.phones.blockedHint": "다시 허용할 때까지 연결이 차단됩니다.",
      "s.phones.allow": "허용"
    }
  },
  "id": {
    "strings": {
      "s.phones.notLock": "Pilihan ini soal tata letak, bukan hak akses: setiap ponsel yang terhubung dapat memakai semua yang disediakan PhoneBox untuk ponsel. Putuskan ponsel yang tidak lagi Anda percayai. Untuk layar yang bisa dijangkau orang lain, pasangkan browser sebagai hanya lihat.",
      "s.phones.usbBlockNotSaved": "Ponsel diputus, tetapi blokir USB-nya tidak dapat disimpan: setelah agen dimulai ulang, kunci USB-nya diterima lagi",
      "s.phones.disconnect": "Putuskan",
      "s.phones.disconnectConfirm": "Putuskan ponsel ini dan blokir agar tidak tersambung lagi sampai Anda mengizinkannya?\n\nIni juga mengganti kunci Wi-Fi: semua ponsel lain lewat Wi-Fi perlu dipasangkan lagi.",
      "s.phones.disconnected": "Ponsel diputuskan",
      "s.phones.allowed": "Ponsel diizinkan tersambung lagi",
      "s.phones.actionFailed": "Tindakan gagal",
      "s.phones.blockedTitle": "Ponsel yang diputuskan",
      "s.phones.blockedHint": "Diblokir sampai diizinkan lagi.",
      "s.phones.allow": "Izinkan"
    }
  },
  "th": {
    "strings": {
      "s.phones.notLock": "ตัวเลือกนี้เกี่ยวกับการจัดวาง ไม่ใช่สิทธิ์การเข้าถึง โทรศัพท์ทุกเครื่องที่เชื่อมต่อใช้ทุกอย่างที่ PhoneBox มีให้โทรศัพท์ได้ ตัดการเชื่อมต่อโทรศัพท์ที่คุณไม่ไว้ใจแล้ว สำหรับหน้าจอที่คนอื่นเข้าถึงได้ ให้จับคู่เบราว์เซอร์แบบดูอย่างเดียว",
      "s.phones.usbBlockNotSaved": "ตัดการเชื่อมต่อโทรศัพท์แล้ว แต่บันทึกการบล็อก USB ไม่ได้ หลังเอเจนต์รีสตาร์ต คีย์ USB ของโทรศัพท์จะถูกยอมรับอีกครั้ง",
      "s.phones.disconnect": "ตัดการเชื่อมต่อ",
      "s.phones.disconnectConfirm": "ตัดการเชื่อมต่อโทรศัพท์เครื่องนี้และบล็อกไม่ให้เชื่อมต่ออีกจนกว่าคุณจะอนุญาตใช่ไหม\n\nการทำเช่นนี้จะเปลี่ยนคีย์ Wi-Fi ด้วย: โทรศัพท์เครื่องอื่นทั้งหมดที่ใช้ Wi-Fi ต้องจับคู่ใหม่",
      "s.phones.disconnected": "ตัดการเชื่อมต่อโทรศัพท์แล้ว",
      "s.phones.allowed": "อนุญาตให้โทรศัพท์เชื่อมต่อใหม่แล้ว",
      "s.phones.actionFailed": "การดำเนินการล้มเหลว",
      "s.phones.blockedTitle": "โทรศัพท์ที่ตัดการเชื่อมต่อ",
      "s.phones.blockedHint": "ถูกบล็อกจนกว่าจะได้รับอนุญาตอีกครั้ง",
      "s.phones.allow": "อนุญาต"
    }
  },
  "uk": {
    "strings": {
      "s.phones.notLock": "Цей вибір стосується розташування, а не прав: кожен під’єднаний телефон може користуватися всім, що PhoneBox надає телефонам. Від’єднайте телефон, якому більше не довіряєте. Для екрана, доступного іншим, під’єднайте браузер лише для перегляду.",
      "s.phones.usbBlockNotSaved": "Телефон від’єднано, але його блокування USB не вдалося зберегти: після перезапуску агента його USB-ключ знову прийматиметься",
      "s.phones.disconnect": "Від'єднати",
      "s.phones.disconnectConfirm": "Від'єднати цей телефон і заборонити йому підключатися, доки ви не дозволите?\n\nЦе також змінює ключ Wi-Fi: усі інші телефони через Wi-Fi доведеться з'єднати знову.",
      "s.phones.disconnected": "Телефон від'єднано",
      "s.phones.allowed": "Телефону дозволено підключитися знову",
      "s.phones.actionFailed": "Не вдалося виконати дію",
      "s.phones.blockedTitle": "Від'єднані телефони",
      "s.phones.blockedHint": "Підключення заборонено, доки його не буде дозволено знову.",
      "s.phones.allow": "Дозволити"
    }
  },
  "hi": {
    "strings": {
      "s.phones.notLock": "यह चुनाव लेआउट के लिए है, पहुँच के लिए नहीं: जुड़ा हुआ हर फ़ोन वह सब इस्तेमाल कर सकता है जो PhoneBox फ़ोन को देता है। जिस फ़ोन पर अब भरोसा नहीं है, उसे डिस्कनेक्ट करें। जिस स्क्रीन तक दूसरे लोग पहुँच सकते हैं, उसके लिए ब्राउज़र को केवल देखने के लिए पेयर करें।",
      "s.phones.usbBlockNotSaved": "फ़ोन डिस्कनेक्ट हो गया, लेकिन उसका USB ब्लॉक सहेजा नहीं जा सका: एजेंट के फिर से शुरू होने के बाद उसकी USB कुंजी फिर स्वीकार होगी",
      "s.phones.disconnect": "डिस्कनेक्ट करें",
      "s.phones.disconnectConfirm": "इस फ़ोन को डिस्कनेक्ट करें और जब तक आप अनुमति न दें, इसे फिर से कनेक्ट होने से रोकें?\n\nइससे Wi-Fi कुंजी भी बदल जाती है: Wi-Fi पर बाकी सभी फ़ोन को फिर से पेयर करना होगा।",
      "s.phones.disconnected": "फ़ोन डिस्कनेक्ट हो गया",
      "s.phones.allowed": "फ़ोन को फिर से कनेक्ट होने की अनुमति दी गई",
      "s.phones.actionFailed": "कार्रवाई विफल रही",
      "s.phones.blockedTitle": "डिस्कनेक्ट किए गए फ़ोन",
      "s.phones.blockedHint": "फिर से अनुमति मिलने तक कनेक्ट होने से रोका गया।",
      "s.phones.allow": "अनुमति दें"
    }
  },
  "cs": {
    "strings": {
      "s.phones.notLock": "Tato volba se týká rozvržení, ne oprávnění: každý připojený telefon může používat vše, co PhoneBox telefonům nabízí. Odpojte telefon, kterému už nevěříte. Pro obrazovku, ke které mají přístup ostatní, spárujte prohlížeč jen pro zobrazení.",
      "s.phones.usbBlockNotSaved": "Telefon odpojen, ale jeho blokování USB se nepodařilo uložit: po restartu agenta bude jeho klíč USB znovu přijat",
      "s.phones.disconnect": "Odpojit",
      "s.phones.disconnectConfirm": "Odpojit tento telefon a blokovat jeho připojení, dokud ho znovu nepovolíte?\n\nTím se změní i klíč Wi-Fi: všechny ostatní telefony přes Wi-Fi bude nutné znovu spárovat.",
      "s.phones.disconnected": "Telefon odpojen",
      "s.phones.allowed": "Telefon se může znovu připojit",
      "s.phones.actionFailed": "Akce se nezdařila",
      "s.phones.blockedTitle": "Odpojené telefony",
      "s.phones.blockedHint": "Zablokováno, dokud nebude znovu povoleno.",
      "s.phones.allow": "Povolit"
    }
  },
  "ar": {
    "strings": {
      "s.phones.notLock": "يتعلق هذا الاختيار بالتخطيط لا بالصلاحيات: يمكن لكل هاتف متصل استخدام كل ما يقدمه PhoneBox للهواتف. افصل أي هاتف لم تعد تثق به. وللشاشة التي يصل إليها آخرون، اقرن متصفحًا للعرض فقط.",
      "s.phones.usbBlockNotSaved": "تم فصل الهاتف، لكن تعذّر حفظ حظر USB الخاص به: بعد إعادة تشغيل الوكيل، يُقبل مفتاح USB الخاص به من جديد",
      "s.phones.disconnect": "قطع الاتصال",
      "s.phones.disconnectConfirm": "هل تريد قطع اتصال هذا الهاتف ومنعه من الاتصال مجددًا حتى تسمح له؟\n\nسيؤدي هذا أيضًا إلى تغيير مفتاح Wi-Fi: يجب إقران جميع الهواتف الأخرى المتصلة عبر Wi-Fi من جديد.",
      "s.phones.disconnected": "تم قطع اتصال الهاتف",
      "s.phones.allowed": "تم السماح للهاتف بإعادة الاتصال",
      "s.phones.actionFailed": "فشل الإجراء",
      "s.phones.blockedTitle": "الهواتف المقطوع اتصالها",
      "s.phones.blockedHint": "ممنوع من الاتصال حتى يُسمح له مجددًا.",
      "s.phones.allow": "السماح"
    }
  },
  "fa": {
    "strings": {
      "s.phones.notLock": "این انتخاب درباره چیدمان است، نه دسترسی: هر گوشی متصل می‌تواند از همه امکاناتی که PhoneBox به گوشی‌ها می‌دهد استفاده کند. گوشی‌ای را که دیگر به آن اعتماد ندارید قطع کنید. برای صفحه‌ای که دیگران به آن دسترسی دارند، یک مرورگر را فقط برای مشاهده جفت کنید.",
      "s.phones.usbBlockNotSaved": "گوشی قطع شد، اما مسدودسازی USB آن ذخیره نشد: پس از راه‌اندازی دوباره ایجنت، کلید USB آن دوباره پذیرفته می‌شود",
      "s.phones.disconnect": "قطع اتصال",
      "s.phones.disconnectConfirm": "این گوشی قطع شود و تا وقتی اجازه نداده‌اید نتواند دوباره وصل شود؟\n\nاین کار کلید Wi-Fi را هم تغییر می‌دهد: همه گوشی‌های دیگر روی Wi-Fi باید دوباره جفت شوند.",
      "s.phones.disconnected": "گوشی قطع شد",
      "s.phones.allowed": "گوشی اجازه اتصال دوباره دارد",
      "s.phones.actionFailed": "عملیات ناموفق بود",
      "s.phones.blockedTitle": "گوشی‌های قطع‌شده",
      "s.phones.blockedHint": "تا وقتی دوباره اجازه داده نشود، نمی‌توانند وصل شوند.",
      "s.phones.allow": "اجازه دادن"
    }
  },
  "zh-Hant": {
    "strings": {
      "s.phones.notLock": "此選擇只影響版面，不影響權限：每部已連線的手機都可以使用 PhoneBox 提供給手機的全部功能。請中斷不再信任的手機。對於他人可以接觸到的螢幕，請以僅供檢視的方式配對瀏覽器。",
      "s.phones.usbBlockNotSaved": "手機已中斷連線，但無法儲存其 USB 封鎖：代理程式重新啟動後，其 USB 金鑰會再次被接受",
      "s.phones.disconnect": "中斷連線",
      "s.phones.disconnectConfirm": "要中斷這支手機的連線，並在你允許之前阻止它再次連線嗎？\n\n這也會更換 Wi-Fi 金鑰：所有其他透過 Wi-Fi 連線的手機都需要重新配對。",
      "s.phones.disconnected": "手機已中斷連線",
      "s.phones.allowed": "已允許手機重新連線",
      "s.phones.actionFailed": "操作失敗",
      "s.phones.blockedTitle": "已中斷連線的手機",
      "s.phones.blockedHint": "在再次允許之前禁止連線。",
      "s.phones.allow": "允許"
    }
  }
}));
