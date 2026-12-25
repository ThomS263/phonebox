'use strict';
// PhoneBox interface translations for the Task board widget with GitHub as its source (docs/GITHUB-TASKS.md). See
// docs/DEVELOPMENT.md for the locale checks.
// Loads after locale-zz-night.js and uses its deep merge (check-release.py parses the literal below).
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": {
    "strings": {
      "w.tasks.setup": "Choose a repository in this widget's settings",
      "w.tasks.none": "No open issue has this label",
      "w.tasks.noTasks": "This issue has no task list",
      "w.tasks.noGh": "GitHub CLI (gh) is not on the computer",
      "w.tasks.signedOut": "Sign in on the computer: gh auth login",
      "w.tasks.refused": "GitHub refused access to these repositories",
      "w.tasks.failed": "GitHub did not answer",
      "w.tasks.unreadable": "Repositories GitHub did not show: {n}",
      "w.tasks.place": "Issue {i} of {n}",
      "w.tasks.prev": "Previous issue",
      "w.tasks.next": "Next issue",
      "w.tasks.pick": "Choose an issue",
      "w.tasks.done": "Done",
      "w.tasks.open": "To do",
      "w.tasks.tickOff": "Turn on ticking in this widget's settings",
      "w.tasks.tickChanged": "The issue has changed: nothing was ticked",
      "w.tasks.tickTwice": "This task is in the issue more than once: tick it on GitHub",
      "w.tasks.tickRefused": "GitHub did not allow this change"
    }
  },
  "tr": {
    "strings": {
      "w.tasks.setup": "Bu widget'ın ayarlarında bir depo seçin",
      "w.tasks.none": "Bu etikete sahip açık issue yok",
      "w.tasks.noTasks": "Bu issue'da görev listesi yok",
      "w.tasks.noGh": "GitHub CLI (gh) bilgisayarda yok",
      "w.tasks.signedOut": "Bilgisayarda oturum açın: gh auth login",
      "w.tasks.refused": "GitHub bu depolara erişimi reddetti",
      "w.tasks.failed": "GitHub yanıt vermedi",
      "w.tasks.unreadable": "GitHub'ın göstermediği depolar: {n}",
      "w.tasks.place": "Issue {i} / {n}",
      "w.tasks.prev": "Önceki issue",
      "w.tasks.next": "Sonraki issue",
      "w.tasks.pick": "Bir issue seçin",
      "w.tasks.done": "Tamamlandı",
      "w.tasks.open": "Yapılacak",
      "w.tasks.tickOff": "Bu widget'ın ayarlarında işaretlemeyi açın",
      "w.tasks.tickChanged": "Issue değişti: hiçbir şey işaretlenmedi",
      "w.tasks.tickTwice": "Bu görev issue'da birden fazla kez var: GitHub'da işaretleyin",
      "w.tasks.tickRefused": "GitHub bu değişikliğe izin vermedi"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Görevleri telefondan işaretle (dokunmak GitHub'daki issue'yu değiştirir)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Son tarihe göre Trello kartlarınız veya GitHub issue'larınızın görev listeleri (salt okunur; bkz. docs/TRELLO.md ve docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Depolar (sahip/ad, her satıra bir tane; en fazla 8). Özel depolardaki başlıklar ve görevler de telefonda görünür",
      "Show the open issues with this label": "Bu etikete sahip açık issue'ları göster",
      "Trello": "Trello"
    }
  },
  "de": {
    "strings": {
      "w.tasks.setup": "Wähle ein Repository in den Einstellungen dieses Widgets",
      "w.tasks.none": "Kein offenes Issue hat dieses Label",
      "w.tasks.noTasks": "Dieses Issue hat keine Aufgabenliste",
      "w.tasks.noGh": "GitHub CLI (gh) ist nicht auf dem Computer",
      "w.tasks.signedOut": "Am Computer anmelden: gh auth login",
      "w.tasks.refused": "GitHub hat den Zugriff auf diese Repositorys verweigert",
      "w.tasks.failed": "GitHub hat nicht geantwortet",
      "w.tasks.unreadable": "Von GitHub nicht angezeigte Repositorys: {n}",
      "w.tasks.place": "Issue {i} von {n}",
      "w.tasks.prev": "Vorheriges Issue",
      "w.tasks.next": "Nächstes Issue",
      "w.tasks.pick": "Issue auswählen",
      "w.tasks.done": "Erledigt",
      "w.tasks.open": "Zu erledigen",
      "w.tasks.tickOff": "Schalte das Abhaken in den Einstellungen dieses Widgets ein",
      "w.tasks.tickChanged": "Das Issue hat sich geändert: nichts wurde abgehakt",
      "w.tasks.tickTwice": "Diese Aufgabe steht mehrmals im Issue: hake sie auf GitHub ab",
      "w.tasks.tickRefused": "GitHub hat diese Änderung nicht erlaubt"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Aufgaben am Telefon abhaken (ein Tippen ändert das Issue auf GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Deine Trello-Karten nach Fälligkeit oder die Aufgabenlisten deiner GitHub-Issues (nur lesend; siehe docs/TRELLO.md und docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repositorys (Besitzer/Name, eines pro Zeile; bis zu 8). Titel und Aufgaben aus privaten Repositorys erscheinen auch auf dem Telefon",
      "Show the open issues with this label": "Offene Issues mit diesem Label anzeigen",
      "Trello": "Trello"
    }
  },
  "fr": {
    "strings": {
      "w.tasks.setup": "Choisissez un dépôt dans les réglages de ce widget",
      "w.tasks.none": "Aucune issue ouverte n'a cette étiquette",
      "w.tasks.noTasks": "Cette issue n'a pas de liste de tâches",
      "w.tasks.noGh": "GitHub CLI (gh) n'est pas sur l'ordinateur",
      "w.tasks.signedOut": "Connectez-vous sur l'ordinateur : gh auth login",
      "w.tasks.refused": "GitHub a refusé l'accès à ces dépôts",
      "w.tasks.failed": "GitHub n'a pas répondu",
      "w.tasks.unreadable": "Dépôts que GitHub n'a pas montrés : {n}",
      "w.tasks.place": "Issue {i} sur {n}",
      "w.tasks.prev": "Issue précédente",
      "w.tasks.next": "Issue suivante",
      "w.tasks.pick": "Choisir une issue",
      "w.tasks.done": "Fait",
      "w.tasks.open": "À faire",
      "w.tasks.tickOff": "Activez les cases à cocher dans les réglages de ce widget",
      "w.tasks.tickChanged": "L'issue a changé : rien n'a été coché",
      "w.tasks.tickTwice": "Cette tâche est plusieurs fois dans l'issue : cochez-la sur GitHub",
      "w.tasks.tickRefused": "GitHub n'a pas permis ce changement"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Cocher les tâches depuis le téléphone (un appui modifie l'issue sur GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Vos cartes Trello par échéance, ou les listes de tâches de vos issues GitHub (lecture seule ; voir docs/TRELLO.md et docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Dépôts (propriétaire/nom, un par ligne ; 8 au plus). Les titres et les tâches des dépôts privés s'affichent aussi sur le téléphone",
      "Show the open issues with this label": "Afficher les issues ouvertes avec cette étiquette",
      "Trello": "Trello"
    }
  },
  "es": {
    "strings": {
      "w.tasks.setup": "Elige un repositorio en los ajustes de este widget",
      "w.tasks.none": "Ninguna issue abierta tiene esta etiqueta",
      "w.tasks.noTasks": "Esta issue no tiene lista de tareas",
      "w.tasks.noGh": "GitHub CLI (gh) no está en el ordenador",
      "w.tasks.signedOut": "Inicia sesión en el ordenador: gh auth login",
      "w.tasks.refused": "GitHub denegó el acceso a estos repositorios",
      "w.tasks.failed": "GitHub no respondió",
      "w.tasks.unreadable": "Repositorios que GitHub no mostró: {n}",
      "w.tasks.place": "Issue {i} de {n}",
      "w.tasks.prev": "Issue anterior",
      "w.tasks.next": "Issue siguiente",
      "w.tasks.pick": "Elegir una issue",
      "w.tasks.done": "Hecho",
      "w.tasks.open": "Por hacer",
      "w.tasks.tickOff": "Activa marcar tareas en los ajustes de este widget",
      "w.tasks.tickChanged": "La issue ha cambiado: no se marcó nada",
      "w.tasks.tickTwice": "Esta tarea está más de una vez en la issue: márcala en GitHub",
      "w.tasks.tickRefused": "GitHub no permitió este cambio"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Marcar tareas desde el teléfono (un toque cambia la issue en GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Tus tarjetas de Trello por fecha de vencimiento, o las listas de tareas de tus issues de GitHub (solo lectura; consulta docs/TRELLO.md y docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repositorios (propietario/nombre, uno por línea; hasta 8). Los títulos y las tareas de repositorios privados también se ven en el teléfono",
      "Show the open issues with this label": "Mostrar las issues abiertas con esta etiqueta",
      "Trello": "Trello"
    }
  },
  "it": {
    "strings": {
      "w.tasks.setup": "Scegli un repository nelle impostazioni di questo widget",
      "w.tasks.none": "Nessuna issue aperta ha questa etichetta",
      "w.tasks.noTasks": "Questa issue non ha un elenco di attività",
      "w.tasks.noGh": "GitHub CLI (gh) non è sul computer",
      "w.tasks.signedOut": "Accedi sul computer: gh auth login",
      "w.tasks.refused": "GitHub ha negato l'accesso a questi repository",
      "w.tasks.failed": "GitHub non ha risposto",
      "w.tasks.unreadable": "Repository che GitHub non ha mostrato: {n}",
      "w.tasks.place": "Issue {i} di {n}",
      "w.tasks.prev": "Issue precedente",
      "w.tasks.next": "Issue successiva",
      "w.tasks.pick": "Scegli una issue",
      "w.tasks.done": "Fatto",
      "w.tasks.open": "Da fare",
      "w.tasks.tickOff": "Attiva la spunta nelle impostazioni di questo widget",
      "w.tasks.tickChanged": "La issue è cambiata: non è stato spuntato nulla",
      "w.tasks.tickTwice": "Questa attività è più volte nella issue: spuntala su GitHub",
      "w.tasks.tickRefused": "GitHub non ha permesso questa modifica"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Spunta le attività dal telefono (un tocco modifica la issue su GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Le tue schede Trello per scadenza o gli elenchi di attività delle tue issue GitHub (sola lettura; vedi docs/TRELLO.md e docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repository (proprietario/nome, uno per riga; fino a 8). I titoli e le attività dei repository privati compaiono anche sul telefono",
      "Show the open issues with this label": "Mostra le issue aperte con questa etichetta",
      "Trello": "Trello"
    }
  },
  "pt": {
    "strings": {
      "w.tasks.setup": "Escolha um repositório nas definições deste widget",
      "w.tasks.none": "Nenhuma issue aberta tem esta etiqueta",
      "w.tasks.noTasks": "Esta issue não tem lista de tarefas",
      "w.tasks.noGh": "O GitHub CLI (gh) não está no computador",
      "w.tasks.signedOut": "Inicie sessão no computador: gh auth login",
      "w.tasks.refused": "O GitHub recusou o acesso a estes repositórios",
      "w.tasks.failed": "O GitHub não respondeu",
      "w.tasks.unreadable": "Repositórios que o GitHub não mostrou: {n}",
      "w.tasks.place": "Issue {i} de {n}",
      "w.tasks.prev": "Issue anterior",
      "w.tasks.next": "Issue seguinte",
      "w.tasks.pick": "Escolher uma issue",
      "w.tasks.done": "Feito",
      "w.tasks.open": "Por fazer",
      "w.tasks.tickOff": "Ative a marcação nas definições deste widget",
      "w.tasks.tickChanged": "A issue mudou: nada foi marcado",
      "w.tasks.tickTwice": "Esta tarefa está mais de uma vez na issue: marque-a no GitHub",
      "w.tasks.tickRefused": "O GitHub não permitiu esta alteração"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Marcar tarefas no telemóvel (um toque altera a issue no GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Os seus cartões do Trello por data limite, ou as listas de tarefas das suas issues do GitHub (só leitura; ver docs/TRELLO.md e docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repositórios (proprietário/nome, um por linha; até 8). Os títulos e as tarefas de repositórios privados também aparecem no telemóvel",
      "Show the open issues with this label": "Mostrar as issues abertas com esta etiqueta",
      "Trello": "Trello"
    }
  },
  "pt-BR": {
    "strings": {
      "w.tasks.setup": "Escolha um repositório nas configurações deste widget",
      "w.tasks.none": "Nenhuma issue aberta tem esta etiqueta",
      "w.tasks.noTasks": "Esta issue não tem lista de tarefas",
      "w.tasks.noGh": "O GitHub CLI (gh) não está no computador",
      "w.tasks.signedOut": "Entre na sua conta no computador: gh auth login",
      "w.tasks.refused": "O GitHub recusou o acesso a estes repositórios",
      "w.tasks.failed": "O GitHub não respondeu",
      "w.tasks.unreadable": "Repositórios que o GitHub não mostrou: {n}",
      "w.tasks.place": "Issue {i} de {n}",
      "w.tasks.prev": "Issue anterior",
      "w.tasks.next": "Próxima issue",
      "w.tasks.pick": "Escolher uma issue",
      "w.tasks.done": "Feito",
      "w.tasks.open": "A fazer",
      "w.tasks.tickOff": "Ative a marcação nas configurações deste widget",
      "w.tasks.tickChanged": "A issue mudou: nada foi marcado",
      "w.tasks.tickTwice": "Esta tarefa aparece mais de uma vez na issue: marque-a no GitHub",
      "w.tasks.tickRefused": "O GitHub não permitiu esta alteração"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Marcar tarefas pelo celular (um toque altera a issue no GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Seus cartões do Trello por data de entrega, ou as listas de tarefas das suas issues do GitHub (somente leitura; veja docs/TRELLO.md e docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repositórios (proprietário/nome, um por linha; até 8). Os títulos e as tarefas de repositórios privados também aparecem no celular",
      "Show the open issues with this label": "Mostrar as issues abertas com esta etiqueta",
      "Trello": "Trello"
    }
  },
  "ro": {
    "strings": {
      "w.tasks.setup": "Alege un depozit în setările acestui widget",
      "w.tasks.none": "Niciun issue deschis nu are această etichetă",
      "w.tasks.noTasks": "Acest issue nu are listă de sarcini",
      "w.tasks.noGh": "GitHub CLI (gh) nu este pe computer",
      "w.tasks.signedOut": "Conectează-te pe computer: gh auth login",
      "w.tasks.refused": "GitHub a refuzat accesul la aceste depozite",
      "w.tasks.failed": "GitHub nu a răspuns",
      "w.tasks.unreadable": "Depozite pe care GitHub nu le-a arătat: {n}",
      "w.tasks.place": "Issue {i} din {n}",
      "w.tasks.prev": "Issue-ul anterior",
      "w.tasks.next": "Issue-ul următor",
      "w.tasks.pick": "Alege un issue",
      "w.tasks.done": "Gata",
      "w.tasks.open": "De făcut",
      "w.tasks.tickOff": "Activează bifarea în setările acestui widget",
      "w.tasks.tickChanged": "Issue-ul s-a schimbat: nu s-a bifat nimic",
      "w.tasks.tickTwice": "Această sarcină apare de mai multe ori în issue: bifeaz-o pe GitHub",
      "w.tasks.tickRefused": "GitHub nu a permis această modificare"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Bifează sarcinile de pe telefon (o atingere modifică issue-ul pe GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Cardurile tale Trello după termen sau listele de sarcini din issue-urile tale GitHub (doar citire; vezi docs/TRELLO.md și docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Depozite (proprietar/nume, câte unul pe linie; până la 8). Titlurile și sarcinile din depozitele private apar și pe telefon",
      "Show the open issues with this label": "Arată issue-urile deschise cu această etichetă",
      "Trello": "Trello"
    }
  },
  "nl": {
    "strings": {
      "w.tasks.setup": "Kies een repository in de instellingen van deze widget",
      "w.tasks.none": "Geen open issue heeft dit label",
      "w.tasks.noTasks": "Dit issue heeft geen takenlijst",
      "w.tasks.noGh": "GitHub CLI (gh) staat niet op de computer",
      "w.tasks.signedOut": "Meld je aan op de computer: gh auth login",
      "w.tasks.refused": "GitHub weigerde toegang tot deze repository's",
      "w.tasks.failed": "GitHub gaf geen antwoord",
      "w.tasks.unreadable": "Repository's die GitHub niet toonde: {n}",
      "w.tasks.place": "Issue {i} van {n}",
      "w.tasks.prev": "Vorig issue",
      "w.tasks.next": "Volgend issue",
      "w.tasks.pick": "Kies een issue",
      "w.tasks.done": "Klaar",
      "w.tasks.open": "Te doen",
      "w.tasks.tickOff": "Zet afvinken aan in de instellingen van deze widget",
      "w.tasks.tickChanged": "Het issue is veranderd: er is niets afgevinkt",
      "w.tasks.tickTwice": "Deze taak staat meer dan één keer in het issue: vink hem af op GitHub",
      "w.tasks.tickRefused": "GitHub stond deze wijziging niet toe"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Taken afvinken op de telefoon (een tik wijzigt het issue op GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Je Trello-kaarten op vervaldatum, of de takenlijsten van je GitHub-issues (alleen lezen; zie docs/TRELLO.md en docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repository's (eigenaar/naam, één per regel; maximaal 8). Titels en taken uit privérepository's staan ook op de telefoon",
      "Show the open issues with this label": "Open issues met dit label tonen",
      "Trello": "Trello"
    }
  },
  "pl": {
    "strings": {
      "w.tasks.setup": "Wybierz repozytorium w ustawieniach tego widżetu",
      "w.tasks.none": "Żadne otwarte zgłoszenie nie ma tej etykiety",
      "w.tasks.noTasks": "To zgłoszenie nie ma listy zadań",
      "w.tasks.noGh": "Na komputerze nie ma GitHub CLI (gh)",
      "w.tasks.signedOut": "Zaloguj się na komputerze: gh auth login",
      "w.tasks.refused": "GitHub odmówił dostępu do tych repozytoriów",
      "w.tasks.failed": "GitHub nie odpowiedział",
      "w.tasks.unreadable": "Repozytoria, których GitHub nie pokazał: {n}",
      "w.tasks.place": "Zgłoszenie {i} z {n}",
      "w.tasks.prev": "Poprzednie zgłoszenie",
      "w.tasks.next": "Następne zgłoszenie",
      "w.tasks.pick": "Wybierz zgłoszenie",
      "w.tasks.done": "Zrobione",
      "w.tasks.open": "Do zrobienia",
      "w.tasks.tickOff": "Włącz odhaczanie w ustawieniach tego widżetu",
      "w.tasks.tickChanged": "Zgłoszenie się zmieniło: nic nie odhaczono",
      "w.tasks.tickTwice": "To zadanie jest w zgłoszeniu więcej niż raz: odhacz je na GitHubie",
      "w.tasks.tickRefused": "GitHub nie zezwolił na tę zmianę"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Odhaczaj zadania na telefonie (dotknięcie zmienia zgłoszenie na GitHubie)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Twoje karty Trello według terminu lub listy zadań z twoich zgłoszeń GitHub (tylko odczyt; zobacz docs/TRELLO.md i docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repozytoria (właściciel/nazwa, po jednym w wierszu; do 8). Tytuły i zadania z prywatnych repozytoriów też są widoczne na telefonie",
      "Show the open issues with this label": "Pokaż otwarte zgłoszenia z tą etykietą",
      "Trello": "Trello"
    }
  },
  "ru": {
    "strings": {
      "w.tasks.setup": "Выберите репозиторий в настройках этого виджета",
      "w.tasks.none": "Нет открытых issue с этой меткой",
      "w.tasks.noTasks": "В этом issue нет списка задач",
      "w.tasks.noGh": "На компьютере нет GitHub CLI (gh)",
      "w.tasks.signedOut": "Войдите на компьютере: gh auth login",
      "w.tasks.refused": "GitHub отказал в доступе к этим репозиториям",
      "w.tasks.failed": "GitHub не ответил",
      "w.tasks.unreadable": "Репозитории, которые GitHub не показал: {n}",
      "w.tasks.place": "Issue {i} из {n}",
      "w.tasks.prev": "Предыдущий issue",
      "w.tasks.next": "Следующий issue",
      "w.tasks.pick": "Выбрать issue",
      "w.tasks.done": "Готово",
      "w.tasks.open": "Сделать",
      "w.tasks.tickOff": "Включите отметку задач в настройках этого виджета",
      "w.tasks.tickChanged": "Issue изменился: ничего не отмечено",
      "w.tasks.tickTwice": "Эта задача есть в issue несколько раз: отметьте её на GitHub",
      "w.tasks.tickRefused": "GitHub не разрешил это изменение"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Отмечать задачи с телефона (касание меняет issue на GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Ваши карточки Trello по сроку или списки задач из ваших issue на GitHub (только чтение; см. docs/TRELLO.md и docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Репозитории (владелец/имя, по одному в строке; до 8). Заголовки и задачи из приватных репозиториев тоже видны на телефоне",
      "Show the open issues with this label": "Показывать открытые issue с этой меткой",
      "Trello": "Trello"
    }
  },
  "el": {
    "strings": {
      "w.tasks.setup": "Επιλέξτε ένα αποθετήριο στις ρυθμίσεις αυτού του widget",
      "w.tasks.none": "Κανένα ανοιχτό issue δεν έχει αυτή την ετικέτα",
      "w.tasks.noTasks": "Αυτό το issue δεν έχει λίστα εργασιών",
      "w.tasks.noGh": "Το GitHub CLI (gh) δεν υπάρχει στον υπολογιστή",
      "w.tasks.signedOut": "Συνδεθείτε στον υπολογιστή: gh auth login",
      "w.tasks.refused": "Το GitHub αρνήθηκε την πρόσβαση σε αυτά τα αποθετήρια",
      "w.tasks.failed": "Το GitHub δεν απάντησε",
      "w.tasks.unreadable": "Αποθετήρια που δεν έδειξε το GitHub: {n}",
      "w.tasks.place": "Issue {i} από {n}",
      "w.tasks.prev": "Προηγούμενο issue",
      "w.tasks.next": "Επόμενο issue",
      "w.tasks.pick": "Επιλογή issue",
      "w.tasks.done": "Ολοκληρώθηκε",
      "w.tasks.open": "Προς υλοποίηση",
      "w.tasks.tickOff": "Ενεργοποιήστε το τσεκάρισμα στις ρυθμίσεις αυτού του widget",
      "w.tasks.tickChanged": "Το issue άλλαξε: δεν τσεκαρίστηκε τίποτα",
      "w.tasks.tickTwice": "Αυτή η εργασία υπάρχει πολλές φορές στο issue: τσεκάρετέ την στο GitHub",
      "w.tasks.tickRefused": "Το GitHub δεν επέτρεψε αυτή την αλλαγή"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Τσεκάρισμα εργασιών από το τηλέφωνο (ένα άγγιγμα αλλάζει το issue στο GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Οι κάρτες σας στο Trello ανά προθεσμία ή οι λίστες εργασιών των issues σας στο GitHub (μόνο ανάγνωση· δείτε docs/TRELLO.md και docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Αποθετήρια (κάτοχος/όνομα, ένα ανά γραμμή· έως 8). Οι τίτλοι και οι εργασίες ιδιωτικών αποθετηρίων εμφανίζονται και στο τηλέφωνο",
      "Show the open issues with this label": "Εμφάνιση των ανοιχτών issues με αυτή την ετικέτα",
      "Trello": "Trello"
    }
  },
  "vi": {
    "strings": {
      "w.tasks.setup": "Chọn một kho trong cài đặt của widget này",
      "w.tasks.none": "Không có issue đang mở nào có nhãn này",
      "w.tasks.noTasks": "Issue này không có danh sách việc",
      "w.tasks.noGh": "Máy tính chưa có GitHub CLI (gh)",
      "w.tasks.signedOut": "Đăng nhập trên máy tính: gh auth login",
      "w.tasks.refused": "GitHub từ chối quyền truy cập các kho này",
      "w.tasks.failed": "GitHub không trả lời",
      "w.tasks.unreadable": "Số kho GitHub không hiển thị: {n}",
      "w.tasks.place": "Issue {i} / {n}",
      "w.tasks.prev": "Issue trước",
      "w.tasks.next": "Issue sau",
      "w.tasks.pick": "Chọn một issue",
      "w.tasks.done": "Đã xong",
      "w.tasks.open": "Cần làm",
      "w.tasks.tickOff": "Bật đánh dấu trong cài đặt của widget này",
      "w.tasks.tickChanged": "Issue đã thay đổi: chưa đánh dấu gì",
      "w.tasks.tickTwice": "Việc này có nhiều lần trong issue: hãy đánh dấu trên GitHub",
      "w.tasks.tickRefused": "GitHub không cho phép thay đổi này"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Đánh dấu việc từ điện thoại (chạm sẽ thay đổi issue trên GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Các thẻ Trello của bạn theo hạn, hoặc danh sách việc trong các issue GitHub của bạn (chỉ đọc; xem docs/TRELLO.md và docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Các kho (chủ sở hữu/tên, mỗi dòng một kho; tối đa 8). Tiêu đề và việc cần làm từ kho riêng tư cũng hiện trên điện thoại",
      "Show the open issues with this label": "Hiện các issue đang mở có nhãn này",
      "Trello": "Trello"
    }
  },
  "zh": {
    "strings": {
      "w.tasks.setup": "请在此小组件的设置中选择仓库",
      "w.tasks.none": "没有带此标签的未关闭 issue",
      "w.tasks.noTasks": "此 issue 没有任务列表",
      "w.tasks.noGh": "电脑上没有 GitHub CLI (gh)",
      "w.tasks.signedOut": "请在电脑上登录：gh auth login",
      "w.tasks.refused": "GitHub 拒绝访问这些仓库",
      "w.tasks.failed": "GitHub 没有响应",
      "w.tasks.unreadable": "GitHub 未显示的仓库：{n}",
      "w.tasks.place": "第 {i} 个 issue，共 {n} 个",
      "w.tasks.prev": "上一个 issue",
      "w.tasks.next": "下一个 issue",
      "w.tasks.pick": "选择 issue",
      "w.tasks.done": "已完成",
      "w.tasks.open": "待办",
      "w.tasks.tickOff": "请在此小组件的设置中开启勾选",
      "w.tasks.tickChanged": "issue 已更改：未勾选任何任务",
      "w.tasks.tickTwice": "此任务在 issue 中出现多次：请在 GitHub 上勾选",
      "w.tasks.tickRefused": "GitHub 不允许此更改"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "在手机上勾选任务（点按会更改 GitHub 上的 issue）",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "按截止日期显示你的 Trello 卡片，或显示你的 GitHub issue 中的任务列表（只读；参见 docs/TRELLO.md 和 docs/GITHUB-TASKS.md）。",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "仓库（所有者/名称，每行一个；最多 8 个）。私有仓库的标题和任务也会显示在手机上",
      "Show the open issues with this label": "显示带此标签的未关闭 issue",
      "Trello": "Trello"
    }
  },
  "ja": {
    "strings": {
      "w.tasks.setup": "このウィジェットの設定でリポジトリを選んでください",
      "w.tasks.none": "このラベルのオープンな issue はありません",
      "w.tasks.noTasks": "この issue にはタスクリストがありません",
      "w.tasks.noGh": "パソコンに GitHub CLI (gh) がありません",
      "w.tasks.signedOut": "パソコンでサインインしてください: gh auth login",
      "w.tasks.refused": "GitHub がこれらのリポジトリへのアクセスを拒否しました",
      "w.tasks.failed": "GitHub が応答しませんでした",
      "w.tasks.unreadable": "GitHub が表示しなかったリポジトリ: {n}",
      "w.tasks.place": "issue {i} / {n}",
      "w.tasks.prev": "前の issue",
      "w.tasks.next": "次の issue",
      "w.tasks.pick": "issue を選択",
      "w.tasks.done": "完了",
      "w.tasks.open": "未完了",
      "w.tasks.tickOff": "このウィジェットの設定でチェックを有効にしてください",
      "w.tasks.tickChanged": "issue が変更されています: 何もチェックしていません",
      "w.tasks.tickTwice": "このタスクは issue に複数あります: GitHub でチェックしてください",
      "w.tasks.tickRefused": "GitHub がこの変更を許可しませんでした"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "スマホからタスクをチェックする（タップすると GitHub の issue が変わります）",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Trello のカードを期限順に、または GitHub の issue のタスクリストを表示します（読み取り専用。docs/TRELLO.md と docs/GITHUB-TASKS.md を参照）。",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "リポジトリ（所有者/名前、1 行に 1 つ、最大 8）。非公開リポジトリのタイトルとタスクもスマホに表示されます",
      "Show the open issues with this label": "このラベルのオープンな issue を表示",
      "Trello": "Trello"
    }
  },
  "ko": {
    "strings": {
      "w.tasks.setup": "이 위젯의 설정에서 저장소를 선택하세요",
      "w.tasks.none": "이 라벨이 붙은 열린 이슈가 없습니다",
      "w.tasks.noTasks": "이 이슈에는 작업 목록이 없습니다",
      "w.tasks.noGh": "컴퓨터에 GitHub CLI(gh)가 없습니다",
      "w.tasks.signedOut": "컴퓨터에서 로그인하세요: gh auth login",
      "w.tasks.refused": "GitHub가 이 저장소에 대한 접근을 거부했습니다",
      "w.tasks.failed": "GitHub가 응답하지 않았습니다",
      "w.tasks.unreadable": "GitHub가 표시하지 않은 저장소: {n}",
      "w.tasks.place": "이슈 {i} / {n}",
      "w.tasks.prev": "이전 이슈",
      "w.tasks.next": "다음 이슈",
      "w.tasks.pick": "이슈 선택",
      "w.tasks.done": "완료",
      "w.tasks.open": "할 일",
      "w.tasks.tickOff": "이 위젯의 설정에서 체크를 켜세요",
      "w.tasks.tickChanged": "이슈가 변경되었습니다: 체크하지 않았습니다",
      "w.tasks.tickTwice": "이 작업은 이슈에 여러 번 있습니다: GitHub에서 체크하세요",
      "w.tasks.tickRefused": "GitHub가 이 변경을 허용하지 않았습니다"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "휴대폰에서 작업 체크(누르면 GitHub의 이슈가 변경됨)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "마감일순 Trello 카드 또는 GitHub 이슈의 작업 목록(읽기 전용, docs/TRELLO.md 및 docs/GITHUB-TASKS.md 참고).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "저장소(소유자/이름, 한 줄에 하나, 최대 8개). 비공개 저장소의 제목과 작업도 휴대폰에 표시됩니다",
      "Show the open issues with this label": "이 라벨이 붙은 열린 이슈 표시",
      "Trello": "Trello"
    }
  },
  "id": {
    "strings": {
      "w.tasks.setup": "Pilih repositori di pengaturan widget ini",
      "w.tasks.none": "Tidak ada issue terbuka dengan label ini",
      "w.tasks.noTasks": "Issue ini tidak punya daftar tugas",
      "w.tasks.noGh": "GitHub CLI (gh) tidak ada di komputer",
      "w.tasks.signedOut": "Masuk di komputer: gh auth login",
      "w.tasks.refused": "GitHub menolak akses ke repositori ini",
      "w.tasks.failed": "GitHub tidak menjawab",
      "w.tasks.unreadable": "Repositori yang tidak ditampilkan GitHub: {n}",
      "w.tasks.place": "Issue {i} dari {n}",
      "w.tasks.prev": "Issue sebelumnya",
      "w.tasks.next": "Issue berikutnya",
      "w.tasks.pick": "Pilih issue",
      "w.tasks.done": "Selesai",
      "w.tasks.open": "Belum selesai",
      "w.tasks.tickOff": "Aktifkan pencentangan di pengaturan widget ini",
      "w.tasks.tickChanged": "Issue telah berubah: tidak ada yang dicentang",
      "w.tasks.tickTwice": "Tugas ini ada lebih dari sekali di issue: centang di GitHub",
      "w.tasks.tickRefused": "GitHub tidak mengizinkan perubahan ini"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Centang tugas dari ponsel (ketukan mengubah issue di GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Kartu Trello Anda menurut tenggat, atau daftar tugas dari issue GitHub Anda (hanya baca; lihat docs/TRELLO.md dan docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repositori (pemilik/nama, satu per baris; hingga 8). Judul dan tugas dari repositori privat juga tampil di ponsel",
      "Show the open issues with this label": "Tampilkan issue terbuka dengan label ini",
      "Trello": "Trello"
    }
  },
  "th": {
    "strings": {
      "w.tasks.setup": "เลือกที่เก็บในการตั้งค่าของวิดเจ็ตนี้",
      "w.tasks.none": "ไม่มี issue ที่เปิดอยู่ซึ่งมีป้ายกำกับนี้",
      "w.tasks.noTasks": "issue นี้ไม่มีรายการงาน",
      "w.tasks.noGh": "ไม่มี GitHub CLI (gh) บนคอมพิวเตอร์",
      "w.tasks.signedOut": "ลงชื่อเข้าใช้บนคอมพิวเตอร์: gh auth login",
      "w.tasks.refused": "GitHub ปฏิเสธการเข้าถึงที่เก็บเหล่านี้",
      "w.tasks.failed": "GitHub ไม่ตอบสนอง",
      "w.tasks.unreadable": "ที่เก็บที่ GitHub ไม่แสดง: {n}",
      "w.tasks.place": "issue {i} จาก {n}",
      "w.tasks.prev": "issue ก่อนหน้า",
      "w.tasks.next": "issue ถัดไป",
      "w.tasks.pick": "เลือก issue",
      "w.tasks.done": "เสร็จแล้ว",
      "w.tasks.open": "ต้องทำ",
      "w.tasks.tickOff": "เปิดการทำเครื่องหมายในการตั้งค่าของวิดเจ็ตนี้",
      "w.tasks.tickChanged": "issue เปลี่ยนไปแล้ว: ไม่ได้ทำเครื่องหมายใด",
      "w.tasks.tickTwice": "งานนี้มีมากกว่าหนึ่งครั้งใน issue: ทำเครื่องหมายบน GitHub",
      "w.tasks.tickRefused": "GitHub ไม่อนุญาตการเปลี่ยนแปลงนี้"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "ทำเครื่องหมายงานจากโทรศัพท์ (การแตะจะเปลี่ยน issue บน GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "การ์ด Trello ของคุณตามกำหนดส่ง หรือรายการงานจาก issue บน GitHub ของคุณ (อ่านอย่างเดียว ดู docs/TRELLO.md และ docs/GITHUB-TASKS.md)",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "ที่เก็บ (เจ้าของ/ชื่อ บรรทัดละหนึ่งรายการ สูงสุด 8) ชื่อและงานจากที่เก็บส่วนตัวจะแสดงบนโทรศัพท์ด้วย",
      "Show the open issues with this label": "แสดง issue ที่เปิดอยู่ซึ่งมีป้ายกำกับนี้",
      "Trello": "Trello"
    }
  },
  "uk": {
    "strings": {
      "w.tasks.setup": "Виберіть репозиторій у налаштуваннях цього віджета",
      "w.tasks.none": "Немає відкритих issue з цією міткою",
      "w.tasks.noTasks": "У цьому issue немає списку завдань",
      "w.tasks.noGh": "На комп'ютері немає GitHub CLI (gh)",
      "w.tasks.signedOut": "Увійдіть на комп'ютері: gh auth login",
      "w.tasks.refused": "GitHub відмовив у доступі до цих репозиторіїв",
      "w.tasks.failed": "GitHub не відповів",
      "w.tasks.unreadable": "Репозиторії, які GitHub не показав: {n}",
      "w.tasks.place": "Issue {i} з {n}",
      "w.tasks.prev": "Попередній issue",
      "w.tasks.next": "Наступний issue",
      "w.tasks.pick": "Вибрати issue",
      "w.tasks.done": "Готово",
      "w.tasks.open": "Зробити",
      "w.tasks.tickOff": "Увімкніть позначення в налаштуваннях цього віджета",
      "w.tasks.tickChanged": "Issue змінився: нічого не позначено",
      "w.tasks.tickTwice": "Це завдання є в issue кілька разів: позначте його на GitHub",
      "w.tasks.tickRefused": "GitHub не дозволив цю зміну"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Позначати завдання з телефона (дотик змінює issue на GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Ваші картки Trello за терміном або списки завдань із ваших issue на GitHub (лише читання; див. docs/TRELLO.md і docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Репозиторії (власник/назва, по одному в рядку; до 8). Заголовки й завдання з приватних репозиторіїв теж видно на телефоні",
      "Show the open issues with this label": "Показувати відкриті issue з цією міткою",
      "Trello": "Trello"
    }
  },
  "hi": {
    "strings": {
      "w.tasks.setup": "इस विजेट की सेटिंग में एक रिपॉज़िटरी चुनें",
      "w.tasks.none": "इस लेबल वाला कोई खुला issue नहीं है",
      "w.tasks.noTasks": "इस issue में कार्य सूची नहीं है",
      "w.tasks.noGh": "कंप्यूटर पर GitHub CLI (gh) नहीं है",
      "w.tasks.signedOut": "कंप्यूटर पर साइन इन करें: gh auth login",
      "w.tasks.refused": "GitHub ने इन रिपॉज़िटरी तक पहुँच देने से मना किया",
      "w.tasks.failed": "GitHub ने जवाब नहीं दिया",
      "w.tasks.unreadable": "GitHub ने जो रिपॉज़िटरी नहीं दिखाईं: {n}",
      "w.tasks.place": "issue {i} / {n}",
      "w.tasks.prev": "पिछला issue",
      "w.tasks.next": "अगला issue",
      "w.tasks.pick": "एक issue चुनें",
      "w.tasks.done": "पूरा हुआ",
      "w.tasks.open": "करना है",
      "w.tasks.tickOff": "इस विजेट की सेटिंग में टिक करना चालू करें",
      "w.tasks.tickChanged": "issue बदल गया है: कुछ भी टिक नहीं किया गया",
      "w.tasks.tickTwice": "यह कार्य issue में एक से ज़्यादा बार है: इसे GitHub पर टिक करें",
      "w.tasks.tickRefused": "GitHub ने इस बदलाव की अनुमति नहीं दी"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "फ़ोन से कार्य टिक करें (टैप करने से GitHub पर issue बदलता है)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "नियत तारीख के अनुसार आपके Trello कार्ड, या आपके GitHub issue की कार्य सूचियाँ (केवल पढ़ने के लिए; docs/TRELLO.md और docs/GITHUB-TASKS.md देखें)।",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "रिपॉज़िटरी (मालिक/नाम, हर पंक्ति में एक; अधिकतम 8)। निजी रिपॉज़िटरी के शीर्षक और कार्य भी फ़ोन पर दिखते हैं",
      "Show the open issues with this label": "इस लेबल वाले खुले issue दिखाएँ",
      "Trello": "Trello"
    }
  },
  "cs": {
    "strings": {
      "w.tasks.setup": "Vyberte repozitář v nastavení tohoto widgetu",
      "w.tasks.none": "Žádné otevřené issue nemá tento štítek",
      "w.tasks.noTasks": "Toto issue nemá seznam úkolů",
      "w.tasks.noGh": "GitHub CLI (gh) není v počítači",
      "w.tasks.signedOut": "Přihlaste se v počítači: gh auth login",
      "w.tasks.refused": "GitHub odmítl přístup k těmto repozitářům",
      "w.tasks.failed": "GitHub neodpověděl",
      "w.tasks.unreadable": "Repozitáře, které GitHub nezobrazil: {n}",
      "w.tasks.place": "Issue {i} z {n}",
      "w.tasks.prev": "Předchozí issue",
      "w.tasks.next": "Další issue",
      "w.tasks.pick": "Vybrat issue",
      "w.tasks.done": "Hotovo",
      "w.tasks.open": "Udělat",
      "w.tasks.tickOff": "Zapněte odškrtávání v nastavení tohoto widgetu",
      "w.tasks.tickChanged": "Issue se změnilo: nic nebylo odškrtnuto",
      "w.tasks.tickTwice": "Tento úkol je v issue vícekrát: odškrtněte ho na GitHubu",
      "w.tasks.tickRefused": "GitHub tuto změnu nepovolil"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "Odškrtávat úkoly v telefonu (klepnutí změní issue na GitHubu)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "Vaše karty Trello podle termínu nebo seznamy úkolů z vašich issues na GitHubu (jen pro čtení; viz docs/TRELLO.md a docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "Repozitáře (vlastník/název, jeden na řádek; nejvýše 8). Názvy a úkoly ze soukromých repozitářů se zobrazí i v telefonu",
      "Show the open issues with this label": "Zobrazit otevřená issues s tímto štítkem",
      "Trello": "Trello"
    }
  },
  "ar": {
    "strings": {
      "w.tasks.setup": "اختر مستودعًا في إعدادات هذه الأداة",
      "w.tasks.none": "لا توجد issue مفتوحة بهذا الوسم",
      "w.tasks.noTasks": "لا تحتوي هذه الـ issue على قائمة مهام",
      "w.tasks.noGh": "أداة GitHub CLI (gh) غير موجودة على الكمبيوتر",
      "w.tasks.signedOut": "سجّل الدخول على الكمبيوتر: gh auth login",
      "w.tasks.refused": "رفض GitHub الوصول إلى هذه المستودعات",
      "w.tasks.failed": "لم يستجب GitHub",
      "w.tasks.unreadable": "المستودعات التي لم يعرضها GitHub: {n}",
      "w.tasks.place": "issue {i} من {n}",
      "w.tasks.prev": "الـ issue السابقة",
      "w.tasks.next": "الـ issue التالية",
      "w.tasks.pick": "اختيار issue",
      "w.tasks.done": "تم",
      "w.tasks.open": "للتنفيذ",
      "w.tasks.tickOff": "فعّل وضع العلامات في إعدادات هذه الأداة",
      "w.tasks.tickChanged": "تغيّرت الـ issue: لم يتم وضع أي علامة",
      "w.tasks.tickTwice": "هذه المهمة موجودة أكثر من مرة في الـ issue: ضع العلامة على GitHub",
      "w.tasks.tickRefused": "لم يسمح GitHub بهذا التغيير"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "وضع علامة على المهام من الهاتف (اللمس يغيّر الـ issue على GitHub)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "بطاقات Trello الخاصة بك حسب تاريخ الاستحقاق، أو قوائم المهام في issues الخاصة بك على GitHub (للقراءة فقط؛ راجع docs/TRELLO.md وdocs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "المستودعات (المالك/الاسم، واحد في كل سطر؛ 8 كحد أقصى). تظهر أيضًا على الهاتف عناوين المستودعات الخاصة ومهامها",
      "Show the open issues with this label": "عرض الـ issues المفتوحة بهذا الوسم",
      "Trello": "Trello"
    }
  },
  "zh-Hant": {
    "strings": {
      "w.tasks.setup": "請在此小工具的設定中選擇儲存庫",
      "w.tasks.none": "沒有帶此標籤的開啟中 issue",
      "w.tasks.noTasks": "此 issue 沒有任務清單",
      "w.tasks.noGh": "電腦上沒有 GitHub CLI (gh)",
      "w.tasks.signedOut": "請在電腦上登入：gh auth login",
      "w.tasks.refused": "GitHub 拒絕存取這些儲存庫",
      "w.tasks.failed": "GitHub 沒有回應",
      "w.tasks.unreadable": "GitHub 未顯示的儲存庫：{n}",
      "w.tasks.place": "第 {i} 個 issue，共 {n} 個",
      "w.tasks.prev": "上一個 issue",
      "w.tasks.next": "下一個 issue",
      "w.tasks.pick": "選擇 issue",
      "w.tasks.done": "已完成",
      "w.tasks.open": "待辦",
      "w.tasks.tickOff": "請在此小工具的設定中開啟勾選",
      "w.tasks.tickChanged": "issue 已變更：未勾選任何任務",
      "w.tasks.tickTwice": "此任務在 issue 中出現多次：請在 GitHub 上勾選",
      "w.tasks.tickRefused": "GitHub 不允許此變更"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "在手機上勾選任務（點按會變更 GitHub 上的 issue）",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "依到期日顯示你的 Trello 卡片，或顯示你的 GitHub issue 中的任務清單（唯讀；請參閱 docs/TRELLO.md 與 docs/GITHUB-TASKS.md）。",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "儲存庫（擁有者/名稱，每行一個；最多 8 個）。私人儲存庫的標題和任務也會顯示在手機上",
      "Show the open issues with this label": "顯示帶此標籤的開啟中 issue",
      "Trello": "Trello"
    }
  },
  "fa": {
    "strings": {
      "w.tasks.setup": "یک مخزن را در تنظیمات این ویجت انتخاب کنید",
      "w.tasks.none": "هیچ issue بازی این برچسب را ندارد",
      "w.tasks.noTasks": "این issue فهرست کار ندارد",
      "w.tasks.noGh": "GitHub CLI (gh) روی رایانه نیست",
      "w.tasks.signedOut": "در رایانه وارد شوید: gh auth login",
      "w.tasks.refused": "GitHub دسترسی به این مخزن‌ها را رد کرد",
      "w.tasks.failed": "GitHub پاسخ نداد",
      "w.tasks.unreadable": "مخزن‌هایی که GitHub نشان نداد: {n}",
      "w.tasks.place": "issue {i} از {n}",
      "w.tasks.prev": "issue قبلی",
      "w.tasks.next": "issue بعدی",
      "w.tasks.pick": "انتخاب issue",
      "w.tasks.done": "انجام شد",
      "w.tasks.open": "برای انجام",
      "w.tasks.tickOff": "علامت‌زدن را در تنظیمات این ویجت روشن کنید",
      "w.tasks.tickChanged": "issue تغییر کرده است: چیزی علامت نخورد",
      "w.tasks.tickTwice": "این کار بیش از یک بار در issue هست: آن را در GitHub علامت بزنید",
      "w.tasks.tickRefused": "GitHub این تغییر را اجازه نداد"
    },
    "catalog": {
      "Tick tasks from the phone (a tap changes the issue on GitHub)": "علامت‌زدن کارها از گوشی (لمس، issue را در GitHub تغییر می‌دهد)",
      "Your Trello cards by due date, or the task lists of your GitHub issues (read-only; see docs/TRELLO.md and docs/GITHUB-TASKS.md).": "کارت‌های Trello شما به ترتیب سررسید، یا فهرست کارهای issueهای GitHub شما (فقط خواندنی؛ ببینید docs/TRELLO.md و docs/GITHUB-TASKS.md).",
      "Repositories (owner/name, one per line; up to 8). Titles and tasks from private repositories show on the phone too": "مخزن‌ها (مالک/نام، در هر خط یکی؛ حداکثر ۸). عنوان‌ها و کارهای مخزن‌های خصوصی هم روی گوشی نشان داده می‌شوند",
      "Show the open issues with this label": "نمایش issueهای باز با این برچسب",
      "Trello": "Trello"
    }
  }
}));
