"""A small window for the FFLogs client ID and secret. Saves them on this PC only, outside the project folder, and checks that they work."""
import base64, json, os, threading, tkinter as tk, urllib.error, urllib.request

FILE = os.environ.get("WIPETALLY_FFLOGS_KEY", r"E:\wipetally-logs\fflogs_key.json")
TOKEN = "https://www.fflogs.com/oauth/token"


def works(client, secret):
    """None when FFLogs accepts them, else what went wrong."""
    ask = urllib.request.Request(TOKEN, data=b"grant_type=client_credentials", headers={
        "Authorization": "Basic " + base64.b64encode(f"{client}:{secret}".encode()).decode(),
        "Content-Type": "application/x-www-form-urlencoded", "User-Agent": "raid-tool/1.0"})
    try:
        with urllib.request.urlopen(ask, timeout=30) as answer:
            return None if json.load(answer).get("access_token") else "FFLogs sent no access back."
    except urllib.error.HTTPError as e:
        return "FFLogs does not know this ID and secret. Copy both again." if e.code in (400, 401) else f"FFLogs answered {e.code}. Try again in a few minutes."
    except OSError:
        return "FFLogs could not be reached. Check the connection and try again."


def main():
    window = tk.Tk()
    window.title("FFLogs key for Wipe Tally")
    window.resizable(False, False)
    fields = []
    for row, (label, hidden) in enumerate((("Client ID", ""), ("Client secret", "*"))):
        tk.Label(window, text=label, anchor="w").grid(row=row, column=0, padx=12, pady=8, sticky="w")
        field = tk.Entry(window, width=52, show=hidden)
        field.grid(row=row, column=1, padx=12, pady=8)
        fields.append(field)
    note = tk.Label(window, text="Paste both from the FFLogs page. They stay on this PC.", wraplength=460, justify="left")
    note.grid(row=2, column=0, columnspan=2, padx=12, pady=4, sticky="w")

    def done(client, secret, wrong):
        button.config(state="normal")
        if wrong:
            note.config(text=wrong)
            return
        os.makedirs(os.path.dirname(FILE), exist_ok=True)
        with open(FILE, "w", encoding="utf-8") as f:
            json.dump({"id": client, "secret": secret}, f)
        note.config(text="It works and is saved. You can close this window.")

    def save():
        client, secret = (f.get().strip() for f in fields)
        if not client or not secret:
            note.config(text="Both are needed.")
            return
        button.config(state="disabled")
        note.config(text="Checking with FFLogs...")
        result = []
        threading.Thread(target=lambda: result.append((works(client, secret),)), daemon=True).start()

        def look():
            done(client, secret, result[0][0]) if result else window.after(150, look)
        look()

    button = tk.Button(window, text="Save", width=12, command=save)
    button.grid(row=3, column=1, padx=12, pady=12, sticky="e")
    fields[0].focus()
    window.mainloop()


if __name__ == "__main__":
    main()
