#!/usr/bin/python3
"""DAMX graphical installer: a GTK window on top of setup.sh.

setup.sh does all the work, in one run as root ("setup.sh --batch ACTION",
through pkexec). It announces its progress with "@@DAMX ..." lines; everything
else it prints goes to the details. This window never changes the system itself.
"""

import glob
import os
import random
import re
import subprocess
import sys
import threading

try:
    import gi
    gi.require_version("Gtk", "3.0")
    gi.require_version("Gdk", "3.0")
    from gi.repository import Gdk, GdkPixbuf, GLib, Gtk
except (ImportError, ValueError):
    sys.exit("The graphical installer needs GTK 3 for Python "
             "(python3-gi and gir1.2-gtk-3.0). You can run ./setup.sh instead.")

HERE = os.path.dirname(os.path.realpath(__file__))
SETUP = os.path.join(HERE, "setup.sh")
GUI = "/opt/damx/gui/DivAcerManagerMax"
VERSION_FILE = "/opt/damx/version"

# "Manage DAMX" in the menu starts the copy that setup.sh keeps there
MANAGER = HERE == "/opt/damx/installer"

# MOK Manager runs before Linux, with a US keyboard. These letters are at the
# same place on QWERTY, AZERTY and QWERTZ keyboards.
MOK_LETTERS = "bcdefghijklnoprstuvx"

FR = {
    "DAMX Installer": "Installateur DAMX",
    "Manage DAMX": "Gérer DAMX",
    "Install DAMX": "Installer DAMX",
    "Update DAMX": "Mettre à jour DAMX",
    "Reinstall DAMX": "Réinstaller DAMX",
    "Version {}": "Version {}",
    "Installed: {}  →  new: {}": "Installée : {}  →  nouvelle : {}",
    "earlier version": "version précédente",
    "Computer": "Ordinateur",
    "System": "Système",
    "Enabled": "Activé",
    "Disabled": "Désactivé",
    "Not installed": "Pas installé",
    "Acer driver": "Pilote Acer",
    "DAMX service": "Service DAMX",
    "NitroSense key": "Touche NitroSense",
    "Active": "Actif",
    "Not active": "Inactif",
    "Configured": "Configurée",
    "Not configured": "Non configurée",
    "Also install the Acer driver (recommended)": "Installer aussi le pilote Acer (recommandé)",
    "This is not an Acer computer: DAMX will not work on it.":
        "Ce n'est pas un ordinateur Acer : DAMX n'y fonctionnera pas.",
    "Set up the key…": "Configurer la touche…",
    "Remove the assignment": "Supprimer l'affectation",
    "Turned off in DAMX": "Désactivée dans DAMX",
    "Install": "Installer",
    "Update": "Mettre à jour",
    "Reinstall": "Réinstaller",
    "Repair": "Réparer",
    "Uninstall…": "Désinstaller…",
    "Uninstall": "Désinstaller",
    "Installing…": "Installation en cours…",
    "Updating…": "Mise à jour en cours…",
    "Repairing…": "Réparation en cours…",
    "Uninstalling…": "Désinstallation en cours…",
    "Do not turn off the computer": "Ne pas éteindre l'ordinateur",
    "Please wait…": "Patienter…",
    "Show details": "Afficher les détails",
    "Preparing the new driver": "Préparation du nouveau pilote",
    "Removing the previous version": "Retrait de l'ancienne version",
    "Removing DAMX": "Retrait de DAMX",
    "Installing the driver": "Installation du pilote",
    "Installing the service": "Installation du service",
    "Installing the application": "Installation de l'application",
    "Waiting for your password…": "En attente de votre mot de passe…",
    "Press the NitroSense key": "Appuyez sur la touche NitroSense",
    "It will open DAMX.": "Elle servira à ouvrir DAMX.",
    "{} seconds left": "Encore {} secondes",
    "Skip this step": "Passer cette étape",
    "DAMX is installed": "DAMX est installé",
    "DAMX is up to date": "DAMX est à jour",
    "DAMX is repaired": "DAMX est réparé",
    "DAMX is uninstalled": "DAMX est désinstallé",
    "The key is configured": "La touche est configurée",
    "No key was detected": "Aucune touche détectée",
    "The previous setting has not changed.": "Le réglage précédent n'a pas changé.",
    "Close": "Fermer",
    "Back": "Retour",
    "Open DAMX": "Ouvrir DAMX",
    "Uninstall DAMX?": "Désinstaller DAMX ?",
    "Linux's own Acer driver will take over again": "Le pilote Acer d'origine de Linux reprendra la main",
    "This will remove:\n"
    "• the application, its icon and its start at login\n"
    "• the DAMX service and the NitroSense key\n"
    "• the Acer driver added by DAMX\n\n"
    "You can install it again at any time.":
        "Seront retirés :\n"
        "• l'application, son icône et son démarrage auto\n"
        "• le service DAMX et la touche NitroSense\n"
        "• le pilote Acer ajouté par DAMX\n\n"
        "Vous pourrez le réinstaller à tout moment.",
    "Cancel": "Annuler",
    "Something went wrong": "Un problème est survenu",
    "The driver could not be prepared": "Le pilote n'a pas pu être préparé",
    "Nothing has been changed": "Rien n'a été modifié",
    "Your current version is still in place": "Votre version actuelle est toujours en place",
    "DAMX is not completely installed": "DAMX n'est pas installé complètement",
    "Copy the report": "Copier le rapport",
    "Copied": "Copié",
    "Try again": "Réessayer",
    "Likely cause: the kernel's header files are not installed.":
        "Cause probable : les fichiers « headers » du noyau ne sont pas installés.",
    "Likely cause: another program is installing software (Update Manager?). Wait until it ends.":
        "Cause probable : un autre programme installe des logiciels "
        "(gestionnaire de mises à jour ?). Attendez qu'il ait fini.",
    "Likely cause: no Internet connection.": "Cause probable : pas de connexion Internet.",
    "The system password window could not be opened. You can run ./setup.sh in a terminal instead.":
        "La fenêtre du mot de passe système n'a pas pu s'ouvrir. "
        "Vous pouvez lancer ./setup.sh dans un terminal.",
    "The files of the installer are incomplete. Extract the whole archive, then start it again.":
        "Il manque des fichiers à l'installateur. Extrayez toute l'archive, puis relancez-le.",
    "The driver cannot be built in a folder whose path contains spaces. "
    "Move this folder, then start again:\n{}":
        "Le pilote ne peut pas être compilé dans un dossier dont le chemin contient des espaces. "
        "Déplacez ce dossier, puis relancez :\n{}",
    "One more step: Secure Boot": "Une étape de plus : Secure Boot",
    "The driver must be allowed, only once": "Le pilote doit être autorisé une seule fois",
    "1. Write down this temporary password:": "1. Notez ce mot de passe temporaire :",
    "At least 8 letters, among: {}": "Au moins 8 lettres, parmi : {}",
    "2. Restart. On the blue screen, choose:\n"
    "     <b>Enroll MOK → Continue → Yes</b>\n"
    "3. Enter this password, then start this installer again.":
        "2. Redémarrez. Sur l'écran bleu, choisissez :\n"
        "     <b>Enroll MOK → Continue → Yes</b>\n"
        "3. Entrez ce mot de passe, puis relancez l'installateur.",
    "Restart the computer. On the blue screen, choose:\n"
    "     <b>Enroll MOK → Continue → Yes</b>\n"
    "Enter the temporary password chosen earlier, then start this installer again.":
        "Redémarrez l'ordinateur. Sur l'écran bleu, choisissez :\n"
        "     <b>Enroll MOK → Continue → Yes</b>\n"
        "Entrez le mot de passe temporaire déjà choisi, puis relancez l'installateur.",
    "Later": "Plus tard",
    "Restart": "Redémarrer",
}


def is_french():
    for name in ("LC_ALL", "LC_MESSAGES", "LANG"):
        value = os.environ.get(name)
        if value:
            if value in ("C", "POSIX"):
                return False
            # LANGUAGE has priority over the locale, unless the locale is C
            return (os.environ.get("LANGUAGE") or value).startswith("fr")
    return False


FRENCH = is_french()


def _(text):
    return FR[text] if FRENCH else text


def read(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            return f.read().strip()
    except OSError:
        return ""


def service_active(name):
    try:
        return subprocess.run(["systemctl", "is-active", "--quiet", name]).returncode == 0
    except OSError:
        return False


def secure_boot():
    for path in glob.glob("/sys/firmware/efi/efivars/SecureBoot-*"):
        try:
            with open(path, "rb") as f:
                return f.read()[4:5] == b"\x01"
        except OSError:
            pass
    return False


def os_name():
    match = re.search(r'^PRETTY_NAME="?([^"\n]*)', read("/etc/os-release"), re.M)
    return match.group(1) if match else "Linux"


def new_version():
    match = re.search(r'^SCRIPT_VERSION="([^"]*)"', read(SETUP), re.M)
    return match.group(1) if match else "?"


def likely_cause(log):
    if re.search(r"/lib/modules/\S*build: No such file|headers.* cannot be found", log):
        return _("Likely cause: the kernel's header files are not installed.")
    if "Could not get lock" in log or "Unable to acquire the dpkg" in log:
        return _("Likely cause: another program is installing software (Update Manager?). Wait until it ends.")
    if re.search(r"Temporary failure resolving|Could not resolve", log):
        return _("Likely cause: no Internet connection.")
    return ""


CSS = b"""
.damx-title { font-size: 130%; font-weight: bold; }
.damx-ok { color: #35a854; }
.damx-bad { color: #e0484e; }
.damx-off { opacity: 0.55; }
.damx-big { font-size: 300%; }
.damx-key { font-size: 230%; font-weight: bold; color: #e8792b;
            border: 2px solid #e8792b; border-radius: 10px; padding: 10px 24px; }
.damx-log { font-family: monospace; font-size: 85%; }
"""


def label(text, *classes, markup=False, center=False):
    widget = Gtk.Label(wrap=True, xalign=0.5 if center else 0, max_width_chars=52)
    if center:
        widget.set_justify(Gtk.Justification.CENTER)
    if markup:
        widget.set_markup(text)
    else:
        widget.set_text(text)
    for name in classes:
        widget.get_style_context().add_class(name)
    return widget


class Installer(Gtk.Window):
    STEPS = {
        "prepare": "Preparing the new driver",
        "remove": "Removing the previous version",
        "driver": "Installing the driver",
        "daemon": "Installing the service",
        "app": "Installing the application",
    }
    ACTION_STEPS = {
        "install": ("prepare", "driver", "daemon", "app"),
        "install-no-drivers": ("daemon", "app"),
        "update": ("prepare", "remove", "driver", "daemon", "app"),
        "uninstall": ("remove",),
        "nitro-key": (),
        "nitro-key-remove": (),
    }

    def __init__(self):
        super().__init__(title=_("Manage DAMX" if MANAGER else "DAMX Installer"))
        self.set_default_size(520, 420)
        self.set_position(Gtk.WindowPosition.CENTER)
        self.connect("delete-event", lambda *a: self.process is not None)
        self.connect("destroy", Gtk.main_quit)

        self.process = None
        self.timer = 0
        self.icon = None
        for path in (os.path.join(HERE, "DAMX-GUI", "iconTransparent.png"),
                     os.path.join(HERE, "DAMX-GUI", "icon.png")):
            try:
                self.icon = GdkPixbuf.Pixbuf.new_from_file_at_size(path, 56, 56)
                self.set_icon_from_file(path)
                break
            except GLib.Error:
                pass

        self.outer = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.add(self.outer)
        self.home()

    # --- Building blocks ---

    def page(self, *buttons, centered=False):
        """Empty the window. buttons: (label, callback, style), None = space."""
        if self.timer:
            GLib.source_remove(self.timer)
            self.timer = 0
        for child in self.outer.get_children():
            child.destroy()
        body = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=14, border_width=20)
        if centered:
            body.set_valign(Gtk.Align.CENTER)
        self.outer.pack_start(body, True, True, 0)
        self.outer.pack_start(Gtk.Separator(), False, False, 0)
        footer = Gtk.Box(spacing=10, border_width=14)
        self.outer.pack_start(footer, False, False, 0)
        pack = footer.pack_start
        after = []
        for item in buttons:
            if item is None:
                pack = None
                continue
            text, callback, style = item
            button = Gtk.Button(label=text)
            if style:
                button.get_style_context().add_class(style)
            if callback:
                button.connect("clicked", callback)
            else:
                button.set_sensitive(False)
            if pack:
                pack(button, False, False, 0)
            else:
                after.append(button)
        for button in reversed(after):
            footer.pack_end(button, False, False, 0)
        self.buttons = footer.get_children()
        if after:
            GLib.idle_add(after[-1].grab_focus)
        return body

    def header(self, body, title, subtitle):
        box = Gtk.Box(spacing=14)
        if self.icon:
            box.pack_start(Gtk.Image.new_from_pixbuf(self.icon), False, False, 0)
        texts = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=3, valign=Gtk.Align.CENTER)
        texts.add(label(title, "damx-title"))
        texts.add(label(subtitle, "dim-label"))
        box.pack_start(texts, True, True, 0)
        body.pack_start(box, False, False, 0)

    def table(self, body, rows):
        listbox = Gtk.ListBox(selection_mode=Gtk.SelectionMode.NONE)
        for name, value, style in rows:
            box = Gtk.Box(border_width=9)
            box.pack_start(label(name), True, True, 0)
            value = label(value, *([style] if style else []))
            box.pack_end(value, False, False, 0)
            row = Gtk.ListBoxRow(activatable=False, can_focus=False)
            row.add(box)
            listbox.add(row)
        frame = Gtk.Frame()
        frame.add(listbox)
        body.pack_start(frame, False, False, 0)

    def state_rows(self):
        def row(name, ok, yes, no):
            return (_(name), _(yes if ok else no), "damx-ok" if ok else "damx-bad")
        return [
            row("Acer driver", os.path.isdir("/sys/module/linuwu_sense"), "Active", "Not active"),
            row("DAMX service", service_active("damx-daemon.service"), "Active", "Not active"),
            self.key_row(),
        ]

    @staticmethod
    def key_row():
        if "NITRO_DISABLED=1" in read("/etc/damx/nitro_key.conf"):
            state, style = "Turned off in DAMX", None
        elif (os.path.exists("/etc/damx/nitro_key.conf")
              and service_active("nitro-key-detection.service")):
            state, style = "Configured", "damx-ok"
        else:
            state, style = "Not configured", None
        return _("NitroSense key"), _(state), style

    # --- Screens ---

    def home(self, *_args):
        version = new_version()
        installed = os.path.exists(GUI)
        if installed:
            current = read(VERSION_FILE)
            same = current == version
            if MANAGER:
                title, button = "Manage DAMX", "Repair"
            elif same:
                title, button = "Reinstall DAMX", "Reinstall"
            else:
                title, button = "Update DAMX", "Update"
            body = self.page(
                (_("Uninstall…"), self.confirm_uninstall, None), None,
                (_(button), lambda *a: self.start("update"),
                 None if MANAGER else "suggested-action"))
            self.header(body, _(title),
                        _("Version {}").format(version) if same else
                        _("Installed: {}  →  new: {}").format(current or _("earlier version"), version))
            self.table(body, self.state_rows())
            box = Gtk.Box(spacing=10)
            key = Gtk.Button(label=_("Set up the key…"))
            key.connect("clicked", lambda *a: self.start("nitro-key"))
            box.pack_start(key, False, False, 0)
            if os.path.exists("/etc/damx/nitro_key.conf"):
                remove = Gtk.Button(label=_("Remove the assignment"))
                remove.connect("clicked", lambda *a: self.start("nitro-key-remove"))
                box.pack_start(remove, False, False, 0)
            body.pack_start(box, False, False, 0)
        else:
            driver = Gtk.CheckButton(label=_("Also install the Acer driver (recommended)"), active=True)
            body = self.page(None, (
                _("Install"),
                lambda *a: self.start("install" if driver.get_active() else "install-no-drivers"),
                "suggested-action"))
            vendor = read("/sys/class/dmi/id/sys_vendor")
            acer = "acer" in vendor.lower()
            model = (vendor + " " + read("/sys/class/dmi/id/product_name")).strip() or "?"
            self.header(body, _("Install DAMX"), _("Version {}").format(version))
            self.table(body, [
                (_("Computer"), model, "damx-ok" if acer else "damx-bad"),
                (_("System"), os_name(), None),
                ("Secure Boot", _("Enabled" if secure_boot() else "Disabled"), None),
                ("DAMX", _("Not installed"), None),
            ])
            if not acer:
                body.pack_start(label(_("This is not an Acer computer: DAMX will not work on it."),
                                      "damx-bad"), False, False, 0)
            body.pack_start(driver, False, False, 0)
        self.show_all()

    def confirm_uninstall(self, *_args):
        body = self.page((_("Cancel"), self.home, None), None,
                         (_("Uninstall"), lambda *a: self.start("uninstall"), "destructive-action"))
        self.header(body, _("Uninstall DAMX?"), _("Linux's own Acer driver will take over again"))
        body.pack_start(label(_(
            "This will remove:\n"
            "• the application, its icon and its start at login\n"
            "• the DAMX service and the NitroSense key\n"
            "• the Acer driver added by DAMX\n\n"
            "You can install it again at any time.")), False, False, 0)
        self.show_all()

    def progress(self):
        body = self.page(None, (_("Please wait…"), None, None))
        title = {"update": "Repairing…" if MANAGER else "Updating…", "uninstall": "Uninstalling…",
                 "nitro-key": "NitroSense key", "nitro-key-remove": "NitroSense key"}.get(self.action, "Installing…")
        self.header(body, _(title), _("Do not turn off the computer" if self.begun
                                      else "Waiting for your password…"))
        steps = self.ACTION_STEPS[self.action]
        if steps:
            self.bar = Gtk.ProgressBar()
            body.pack_start(self.bar, False, False, 0)
            box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
            done = steps.index(self.step) if self.step in steps else -1
            for index, step in enumerate(steps):
                name = "Removing DAMX" if self.action == "uninstall" else self.STEPS[step]
                row = Gtk.Box(spacing=12)
                if index == done:
                    mark = Gtk.Spinner(active=True)
                elif index < done:
                    mark = label("✓", "damx-ok")
                else:
                    mark = label("○", "damx-off")
                mark.set_size_request(18, -1)
                row.pack_start(mark, False, False, 0)
                row.pack_start(label(_(name), *(["damx-off"] if index > done else [])), False, False, 0)
                box.add(row)
            body.pack_start(box, False, False, 0)
            self.bar.set_fraction((max(done, 0) + (0.5 if done >= 0 else 0)) / len(steps))
        expander = Gtk.Expander(label=_("Show details"), expanded=self.details)
        expander.connect("notify::expanded",
                         lambda e, _p: setattr(self, "details", e.get_expanded()))
        expander.add(self.log_view())
        body.pack_start(expander, True, True, 0)
        self.show_all()

    def log_view(self):
        view = Gtk.TextView(buffer=self.log, editable=False, cursor_visible=False,
                            wrap_mode=Gtk.WrapMode.WORD_CHAR)
        view.get_style_context().add_class("damx-log")
        scroll = Gtk.ScrolledWindow(min_content_height=130)
        scroll.add(view)
        view.connect("size-allocate", lambda *a: scroll.get_vadjustment().set_value(
            scroll.get_vadjustment().get_upper()))
        return scroll

    def nitro_key(self, seconds):
        def skip(button):
            button.set_sensitive(False)
            self.answer("skip")

        body = self.page((_("Skip this step"), skip, None), centered=True)
        key = label("N", "damx-key", center=True)
        key.set_halign(Gtk.Align.CENTER)
        body.add(key)
        body.add(label(_("Press the NitroSense key"), "damx-title", center=True))
        body.add(label(_("It will open DAMX."), "dim-label", center=True))
        bar = Gtk.ProgressBar(fraction=1)
        text = label(_("{} seconds left").format(seconds), "dim-label", center=True)
        body.add(bar)
        body.add(text)
        left = seconds

        def tick():
            nonlocal left
            left = max(left - 1, 0)
            bar.set_fraction(left / seconds)
            text.set_text(_("{} seconds left").format(left))
            return True
        self.timer = GLib.timeout_add_seconds(1, tick)
        self.show_all()

    def mok(self, ask):
        """Secure Boot. ask: the password is still to be chosen."""
        def valid(text):
            return len(text) >= 8 and all(c in MOK_LETTERS for c in text)

        def restart(_button):
            if ask:
                for button in self.buttons:
                    button.set_sensitive(False)
                entry.set_sensitive(False)
                self.answer(entry.get_text())  # restarts once scheduled, see finished()
            else:
                self.reboot()

        def later(_button):
            if ask:
                self.answer("")
            else:
                self.close()

        body = self.page((_("Later"), later, None), None,
                         (_("Restart"), restart, "suggested-action"))
        self.header(body, _("One more step: Secure Boot"), _("The driver must be allowed, only once"))
        if ask:
            body.pack_start(label(_("1. Write down this temporary password:")), False, False, 0)
            entry = Gtk.Entry(text="".join(random.SystemRandom().choices(MOK_LETTERS, k=8)))
            entry.connect("changed", lambda e: self.buttons[-1].set_sensitive(valid(e.get_text())))
            body.pack_start(entry, False, False, 0)
            body.pack_start(label(_("At least 8 letters, among: {}").format(MOK_LETTERS), "dim-label"),
                            False, False, 0)
            body.pack_start(label(_(
                "2. Restart. On the blue screen, choose:\n"
                "     <b>Enroll MOK → Continue → Yes</b>\n"
                "3. Enter this password, then start this installer again."), markup=True), False, False, 0)
        else:
            body.pack_start(label(_(
                "Restart the computer. On the blue screen, choose:\n"
                "     <b>Enroll MOK → Continue → Yes</b>\n"
                "Enter the temporary password chosen earlier, then start this installer again."),
                markup=True), False, False, 0)
        self.show_all()

    def done(self):
        close = (_("Close"), lambda *a: self.close(), None)
        if self.action == "uninstall":
            body = self.page(None, close, centered=True)
            title, subtitle = "DAMX is uninstalled", ""
        elif self.action == "nitro-key":
            body = self.page((_("Back"), self.home, None), None, close, centered=True)
            title = "The key is configured" if self.key_found else "No key was detected"
            subtitle = "" if self.key_found else _("The previous setting has not changed.")
        else:
            body = self.page(close, None, (_("Open DAMX"), self.open_damx, "suggested-action"),
                             centered=True)
            title = "DAMX is installed"
            if self.action == "update":
                title = "DAMX is repaired" if MANAGER else "DAMX is up to date"
            subtitle = _("Version {}").format(new_version())
        good = self.action != "nitro-key" or self.key_found
        body.add(label("✓" if good else "?", "damx-big", *(["damx-ok"] if good else []), center=True))
        body.add(label(_(title), "damx-title", center=True))
        if subtitle:
            body.add(label(subtitle, "dim-label", center=True))
        if self.action not in ("uninstall", "nitro-key"):
            self.table(body, self.state_rows())
        self.show_all()

    def failed(self, message=""):
        log = self.log_text()

        def copy(button):
            Gtk.Clipboard.get(Gdk.SELECTION_CLIPBOARD).set_text(
                "DAMX {} ({}) - {}\n{}\n\n{}".format(
                    new_version(), self.action, os_name(), os.uname().release, log), -1)
            button.set_label(_("Copied"))

        body = self.page((_("Copy the report"), copy, None), None,
                         (_("Close"), lambda *a: self.close(), None),
                         (_("Try again"), lambda *a: self.start(self.action), "suggested-action"))
        if self.step in (None, "prepare"):
            state = ("Your current version is still in place" if os.path.exists(GUI)
                     else "Nothing has been changed")
        else:
            state = "DAMX is not completely installed"
        self.header(body, _("The driver could not be prepared" if self.step == "prepare"
                            else "Something went wrong"), _(state))
        message = message or likely_cause(log)
        if message:
            body.pack_start(label(message), False, False, 0)
        if log:
            body.pack_start(self.log_view(), True, True, 0)
        self.show_all()

    # --- Running setup.sh ---

    def start(self, action):
        self.action = action
        self.step = None
        self.begun = False
        self.details = False
        self.key_found = False
        self.outcome = None
        self.log = Gtk.TextBuffer()

        if not os.path.isfile(SETUP) or not all(
                os.path.isdir(os.path.join(HERE, name))
                for name in ("DAMX-GUI", "DAMX-Daemon", "Linuwu-Sense")):
            self.failed(_("The files of the installer are incomplete. "
                          "Extract the whole archive, then start it again."))
            return
        if "prepare" in self.ACTION_STEPS[action] and re.search(r"\s", HERE):
            self.failed(_("The driver cannot be built in a folder whose path contains spaces. "
                          "Move this folder, then start again:\n{}").format(HERE))
            return
        try:
            self.process = subprocess.Popen(
                ["pkexec", SETUP, "--batch", action], stdin=subprocess.PIPE,
                stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                text=True, encoding="utf-8", errors="replace")
        except OSError as error:
            self.log.set_text(str(error))
            self.failed(_("The system password window could not be opened. "
                          "You can run ./setup.sh in a terminal instead."))
            return
        self.progress()
        threading.Thread(target=self.follow, args=(self.process,), daemon=True).start()

    def follow(self, process):
        for line in process.stdout:
            GLib.idle_add(self.received, line)
        GLib.idle_add(self.finished, process.wait())

    def answer(self, text):
        try:
            self.process.stdin.write(text + "\n")
            self.process.stdin.flush()
        except (OSError, ValueError):
            pass  # it has just ended: finished() follows

    def log_text(self):
        return self.log.get_text(self.log.get_start_iter(), self.log.get_end_iter(), False).strip()

    def received(self, line):
        if not line.startswith("@@DAMX "):
            line = re.sub(r"\x1b\[[0-9;?]*[A-Za-z]", "", line).split("\r")[-1].rstrip("\n")
            self.log.insert(self.log.get_end_iter(), line + "\n")
            return
        event, *values = line.split()[1:]
        if event == "started":
            self.begun = True
            self.progress()
        elif event == "step":
            self.step = values[0]
            self.progress()
        elif event == "nitro-key":
            self.nitro_key(int(values[0]))
        elif event == "nitro-key-found":
            self.key_found = True
        elif event == "nitro-key-end":
            self.progress()
        elif event == "mok-password":
            self.mok(True)
        else:
            self.outcome = event  # mok-pending, mok-scheduled, cancelled

    def finished(self, status):
        self.process.stdin.close()
        self.process = None
        if self.outcome == "mok-scheduled":
            self.reboot()
        elif self.outcome == "mok-pending":
            self.mok(False)
        elif self.outcome == "cancelled" or (status == 126 and not self.begun):
            self.home()  # "Later", or password window closed
        elif status == 0 and self.action == "nitro-key-remove":
            self.home()  # which shows the new state
        elif status == 0:
            self.done()
        elif not self.begun:
            self.failed(_("The system password window could not be opened. "
                          "You can run ./setup.sh in a terminal instead."))
        else:
            self.failed()

    def reboot(self):
        if subprocess.run(["systemctl", "reboot"]).returncode != 0:
            self.mok(False)

    def open_damx(self, *_args):
        subprocess.Popen([GUI], start_new_session=True, cwd=os.path.expanduser("~"),
                         stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        self.close()


def main():
    if os.geteuid() == 0:
        sys.exit("Start this installer without sudo: it asks for the password itself.")
    if not Gtk.init_check(sys.argv)[0]:
        sys.exit("No graphical session. Run ./setup.sh instead.")
    provider = Gtk.CssProvider()
    provider.load_from_data(CSS)
    Gtk.StyleContext.add_provider_for_screen(
        Gdk.Screen.get_default(), provider, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
    Installer().show_all()
    Gtk.main()


if __name__ == "__main__":
    main()
