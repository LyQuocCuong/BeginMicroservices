# One question to another service, with the standard library.
#   python ask.py GET http://payment/charges/summary
#   python ask.py POSTGRES postgres          says hello to the database
import socket, struct, sys, urllib.error, urllib.request

method, url, *body = sys.argv[1:]
if method == "POSTGRES":
    try:
        with socket.create_connection((url, 5432), timeout=5) as connection:
            connection.sendall(struct.pack("!II", 8, 80877103))      # "do you speak TLS?" It answers S or N.
            hello = connection.recv(1)
            print("the database answers" if hello else "no answer: connection closed")
    except OSError as problem:
        print("no answer:", problem)
    sys.exit()
request = urllib.request.Request(url, method=method, data=body[0].encode() if body else None, headers={"Content-Type": "application/json"})
try:
    with urllib.request.urlopen(request, timeout=5) as answer:
        print(answer.status, answer.read().decode()[:80])
except urllib.error.HTTPError as refusal:
    print(refusal.code, refusal.read().decode().split("\n")[0][:80])
except Exception as problem:
    print("no answer:", getattr(problem, "reason", problem))
