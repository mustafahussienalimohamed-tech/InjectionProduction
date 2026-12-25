"""End-to-end test against a running server: BASE=http://127.0.0.1:5077 ADMIN_PW=... python3 e2e.py"""
import os, sys, json, base64, urllib.request, urllib.error, http.cookiejar, datetime
BASE = os.environ.get("BASE", "http://127.0.0.1:5077"); ADMIN_PW = os.environ["ADMIN_PW"]
fails = 0
def check(name, cond, extra=""):
    global fails
    print(("PASS " if cond else "FAIL ") + name + (" " + str(extra) if not cond else ""))
    fails += (not cond)
class C:
    def __init__(s): s.o = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
    def call(s, path, body=None, hdr=True, method=None):
        h = {"Content-Type": "application/json"}
        if hdr: h["X-App"] = "1"
        rq = urllib.request.Request(BASE + "/api/" + path, data=None if body is None else json.dumps(body).encode(), headers=h, method=method)
        try:
            r = s.o.open(rq); t = r.read(); return r.status, (json.loads(t) if t and r.headers.get_content_type() == "application/json" else t)
        except urllib.error.HTTPError as e:
            t = e.read(); 
            try: return e.code, json.loads(t)
            except Exception: return e.code, t
PW = "Password-12345"
admin = C(); check("admin login", admin.call("login", {"name": "admin", "password": ADMIN_PW})[0] == 200)
check("wrong password 401", C().call("login", {"name": "admin", "password": "x"})[0] == 401)
check("unauthenticated 401", C().call("entries")[0] == 401)
M = lambda i, price, **k: {"id": i, "name": k.get("name", f"ماكينة {i}"), "department": k.get("dept", 1), "price": price, "active": k.get("active", True)}
check("missing X-App header rejected", admin.call("machines", M(1, 1), hdr=False)[0] == 400)
s, cat = admin.call("catalog"); check("legacy migration: injection dept + 5 machines", s == 200 and len(cat["machines"]) == 5 and cat["departments"][0]["name"] == "الحقن", cat)
check("negative price rejected", admin.call("machines", M(1, -5))[0] == 400)
check("unknown department rejected", admin.call("machines", M(1, 5, dept=99))[0] == 400)
check("set prices", all(admin.call("machines", M(i, 9 + i))[0] == 200 for i in range(1, 6)))
users = {}
for i, n in enumerate(["rec", "master", "eng", "cost", "pay", "hr", "audit"], start=1):
    check("create " + n, admin.call("users", {"name": n, "password": PW, "role": i, "machines": [1, 2] if n == "rec" else []})[0] == 200)
    users[n] = C(); users[n].call("login", {"name": n, "password": PW})
check("weak password rejected", admin.call("users", {"name": "weak", "password": "short", "role": 1})[0] == 400)
check("non-admin cannot create users", users["rec"].call("users", {"name": "z", "password": PW, "role": 1})[0] == 403)
check("non-admin cannot change machines", users["rec"].call("machines", M(1, 1))[0] == 403)
check("non-admin cannot add departments", users["rec"].call("departments", {"name": "x", "unit": "y", "active": True})[0] == 403)

d = datetime.date.today(); d -= datetime.timedelta(days=(d.weekday() - 2) % 7); d -= datetime.timedelta(days=7)  # this week's Wednesday
check("non-admin cannot add stages", users["rec"].call("stages", {"name": "x", "department": 1, "price1": 1, "price2": 1, "active": True})[0] == 403)
check("stage needs first-grade price", admin.call("stages", {"name": "x", "department": 1, "price1": 0, "price2": 1, "active": True})[0] == 400)
s_, r_ = admin.call("stages", {"name": "رجالي", "department": 1, "price1": 10, "price2": 6, "active": True}); check("add stage", s_ == 200, r_); st1 = r_["id"]
check("duplicate stage rejected", admin.call("stages", {"name": "رجالي", "department": 1, "price1": 10, "price2": 6, "active": True})[0] == 409)
entry = {"kind": "كاوتش", "machine": 1, "date": str(d), "product": "حذاء", "master": "سعيد", "stageId": st1, "grade1": 900, "grade2": 100, "peeling": 5, "repair": 7, "hours": 8, "notes": "",
         "workers": [{"name": "أحمد", "percent": 33.33}, {"name": "علي", "percent": 33.33}, {"name": "سعيد", "percent": 33.34}]}
check("only recorder creates", users["eng"].call("entries", entry)[0] == 403)
check("machine restriction", users["rec"].call("entries", {**entry, "machine": 3})[0] == 403)
check("percent != 100 rejected", users["rec"].call("entries", {**entry, "workers": [{"name": "a", "percent": 50}]})[0] == 400)
check("negative grade rejected", users["rec"].call("entries", {**entry, "grade2": -1})[0] == 400)
check("fractional pairs rejected", users["rec"].call("entries", {**entry, "grade1": 10.5})[0] == 400)
check("both grades zero rejected", users["rec"].call("entries", {**entry, "grade1": 0, "grade2": 0})[0] == 400)
check("zero hours rejected", users["rec"].call("entries", {**entry, "hours": 0})[0] == 400)
check("missing master rejected", users["rec"].call("entries", {**entry, "master": ""})[0] == 400)
check("unknown stage rejected", users["rec"].call("entries", {**entry, "stageId": 99})[0] == 400)
s, r = users["rec"].call("entries", entry); check("create entry", s == 200, r); eid = r["id"]
check("duplicate rejected", users["rec"].call("entries", entry)[0] == 409)
s, lst = users["rec"].call("entries"); e = lst[0]
check("value = 900x10 + 100x6 = 9600", e["value"] == 9600, e["value"])
check("v2 fields stored", (e["version"], e["master"], e["peeling"], e["repair"], e["hours"]) == (2, "سعيد", 5, 7, 8), e)
check("shares sum exactly to value", round(sum(x["amount"] for x in e["shares"]), 2) == 9600.0, e["shares"])
check("recorder only sees own machines", all(x["machine"] in (1, 2) for x in lst))
check("master cannot approve stage 1", users["master"].call(f"entries/{eid}/approve/1", {})[0] == 403)
check("recorder submits", users["rec"].call(f"entries/{eid}/approve/1", {})[0] == 200)
check("stale approve rejected (409)", users["rec"].call(f"entries/{eid}/approve/1", {})[0] == 409)
check("recorder cannot edit after submit", users["rec"].call(f"entries/{eid}/edit", entry)[0] == 409)
check("engineer cannot skip master", users["eng"].call(f"entries/{eid}/approve/3", {})[0] == 409)
check("master approves", users["master"].call(f"entries/{eid}/approve/2", {})[0] == 200)
# change request by engineer
check("proposal wrong role", users["cost"].call(f"entries/{eid}/proposal", {"grade1": 800, "grade2": 100, "reason": "x"})[0] == 403)
check("proposal needs reason", users["eng"].call(f"entries/{eid}/proposal", {"grade1": 800, "grade2": 100, "reason": ""})[0] == 400)
bad = {"name": "a.pdf", "data": base64.b64encode(b"<html>evil").decode()}
check("non-pdf attachment rejected", users["eng"].call(f"entries/{eid}/proposal", {"grade1": 800, "grade2": 100, "reason": "r", "attachment": bad})[0] == 400)
pdf = {"name": "memo.pdf", "data": base64.b64encode(b"%PDF-1.4 test").decode()}
check("proposal ok", users["eng"].call(f"entries/{eid}/proposal", {"grade1": 800, "grade2": 100, "reason": "عد خاطئ", "attachment": pdf})[0] == 200)
check("engineer approves", users["eng"].call(f"entries/{eid}/approve/3", {})[0] == 200)
check("costing blocked while pending", users["cost"].call(f"entries/{eid}/approve/4", {})[0] == 409)
e = users["cost"].call("entries")[1][0]; cid = e["pending"]["id"]; aid = e["pending"]["attachmentId"]
check("costing can fetch attachment", users["cost"].call(f"attachments/{aid}")[1].startswith(b"%PDF"))
check("recorder can fetch attachment? (own machine)", users["rec"].call(f"attachments/{aid}")[0] == 200)
check("engineer cannot decide", users["eng"].call(f"entries/{eid}/proposal/{cid}/decision", {"accept": True})[0] == 403)
check("reject needs reason", users["cost"].call(f"entries/{eid}/proposal/{cid}/decision", {"accept": False})[0] == 400)
check("costing accepts", users["cost"].call(f"entries/{eid}/proposal/{cid}/decision", {"accept": True, "reason": "ok"})[0] == 200)
e = users["cost"].call("entries")[1][0]; check("grades updated to 800/100", (e["grade1"], e["grade2"]) == (800, 100) and e["value"] == 8600, e)
check("costing approves", users["cost"].call(f"entries/{eid}/approve/4", {})[0] == 200)
check("pay before final rejected", users["pay"].call("payouts", {"machine": 1, "weekStart": str(d)})[0] == 409)
check("payroll approves", users["pay"].call(f"entries/{eid}/approve/5", {})[0] == 200)
check("hr approves", users["hr"].call(f"entries/{eid}/approve/6", {})[0] == 200)
check("audit approves", users["audit"].call(f"entries/{eid}/approve/7", {})[0] == 200)
check("non-wednesday week rejected", users["pay"].call("payouts", {"machine": 1, "weekStart": str(d + datetime.timedelta(days=1))})[0] == 400)
check("only payroll pays", users["hr"].call("payouts", {"machine": 1, "weekStart": str(d)})[0] == 403)
s, r = users["pay"].call("payouts", {"machine": 1, "weekStart": str(d)}); check("payout", s == 200 and r["total"] == 8600, r)
check("double payout rejected", users["pay"].call("payouts", {"machine": 1, "weekStart": str(d)})[0] == 409)
check("distribution needs valid file", users["pay"].call(f"entries/{eid}/distribution", bad)[0] == 400)
check("distribution proof", users["pay"].call(f"entries/{eid}/distribution", pdf)[0] == 200)
e = users["pay"].call("entries")[1][0]; check("status distributed", e["payout"] == "distributed" and e["proofId"])
# return / void flow
e2 = {**entry, "date": str(d + datetime.timedelta(days=1)), "product": "شبشب"}
eid2 = users["rec"].call("entries", e2)[1]["id"]; users["rec"].call(f"entries/{eid2}/approve/1", {})
check("return needs reason", users["master"].call(f"entries/{eid2}/return", {"reason": ""})[0] == 400)
check("master returns", users["master"].call(f"entries/{eid2}/return", {"reason": "خطأ"})[0] == 200)
check("recorder edits returned", users["rec"].call(f"entries/{eid2}/edit", {**e2, "grade1": 500})[0] == 200)
check("recorder voids", users["rec"].call(f"entries/{eid2}/void", {"reason": "تكرار"})[0] == 200)
check("voided cannot be approved", users["rec"].call(f"entries/{eid2}/approve/1", {})[0] == 409)
# csv
s, csv = admin.call(f"report.csv?from={d}&to={d + datetime.timedelta(days=6)}"); check("csv export", s == 200 and "أحمد".encode() in csv)
s, csv = users["rec"].call("entries"); 
# formula injection
fe = {**entry, "date": str(d + datetime.timedelta(days=2)), "product": "=HYPERLINK(1)", "workers": [{"name": "+cmd", "percent": 100}]}
fid = users["rec"].call("entries", fe)[1]["id"]
s, csv = admin.call(f"report.csv?from={d}&to={d + datetime.timedelta(days=6)}"); check("csv neutralises formulas", b'"\'=HYPERLINK' in csv and b'"\'+cmd' in csv)
# sessions & users
check("audit chain intact", admin.call("audit")[1]["intact"] is True)
check("non-audit cannot read audit", users["rec"].call("audit")[0] == 403)
check("admin cannot disable self", admin.call("users", {"name": "admin", "role": 0, "disabled": True})[0] == 400)
check("disable user", admin.call("users", {"name": "hr", "role": 6, "disabled": True})[0] == 200)
check("disabled session revoked", users["hr"].call("entries")[0] == 401)
check("disabled cannot login", C().call("login", {"name": "hr", "password": PW})[0] == 401)
check("password change", users["cost"].call("password", {"current": PW, "password": "New-Password-123"})[0] == 200)
check("old session ended", users["cost"].call("entries")[0] == 401)
check("new password works", C().call("login", {"name": "cost", "password": "New-Password-123"})[0] == 200)
# windows import
old = {"Prices": [5, 5, 5, 5, 5], "Entries": [{"Id": "abc", "Machine": 2, "Date": str(d), "Product": "قديم", "Shift": "الأولى", "Produced": 100, "Rejected": 0, "Price": 5, "Workers": [{"Name": "منى", "Percent": 100}], "Stage": 7, "Notes": "", "History": "h", "Payout": ""}]}
s, r = admin.call("import/windows", old); check("import", s == 200 and r["added"] == 1, r)
imp = [x for x in admin.call("entries")[1] if x["id"] == "win-abc"][0]; check("legacy entry keeps its old value", imp["version"] == 0 and imp["value"] == 500, imp)
check("import idempotent", admin.call("import/windows", old)[1]["skipped"] == 1)
check("import garbage", admin.call("import/windows", {"x": 1})[0] == 400)
# departments and machines
s, r_ = admin.call("departments", {"name": "الطباعة", "unit": "قطعة", "active": True}); check("add department", s == 200, r_); pd = r_["id"]
check("duplicate department rejected", admin.call("departments", {"name": "الطباعة", "unit": "قطعة", "active": True})[0] == 409)
s, r_ = admin.call("machines", {"name": "طابعة 1", "department": pd, "price": 2.5, "active": True}); check("add machine to new dept", s == 200, r_); pm = r_["id"]
check("new machine id follows old ones", pm == 6, pm)
check("duplicate machine name in dept rejected", admin.call("machines", {"name": "طابعة 1", "department": pd, "price": 1, "active": True})[0] == 409)
check("user assigned to new machine", admin.call("users", {"name": "printrec", "password": PW, "role": 1, "machines": [pm]})[0] == 200)
check("unknown machine in user rejected", admin.call("users", {"name": "bad", "password": PW, "role": 1, "machines": [77]})[0] == 400)
pr = C(); pr.call("login", {"name": "printrec", "password": PW})
s_, r_ = admin.call("stages", {"name": "حريمي", "department": pd, "price1": 2.5, "price2": 1, "active": True}); check("add stage in printing", s_ == 200, r_); pst = r_["id"]
check("stage of another department rejected", users["rec"].call("entries", {**entry, "stageId": pst, "product": "س"})[0] == 400)
pe = {**entry, "machine": pm, "product": "قميص", "grade1": 400, "grade2": 0, "stageId": pst, "date": str(d)}
check("recorder limited to its machine", pr.call("entries", {**entry, "machine": 1})[0] == 403)
s, r_ = pr.call("entries", pe); check("entry on printing machine", s == 200, r_)
e = [x for x in pr.call("entries")[1] if x["machine"] == pm][0]; check("printing value = 400 x 2.5", e["value"] == 1000, e)
check("stage prices frozen on entry", (e["price1"], e["price2"]) == (2.5, 1), e)
admin.call("stages", {"id": pst, "name": "حريمي", "department": pd, "price1": 9, "price2": 1, "active": True})
e = [x for x in pr.call("entries")[1] if x["machine"] == pm][0]; check("stage price change keeps old entry value", e["value"] == 1000)
s, csv = admin.call(f"report.csv?from={d}&to={d + datetime.timedelta(days=6)}&machine={pm}"); check("csv has department+machine name", "الطباعة".encode() in csv and "طابعة 1".encode() in csv)
admin.call("machines", {"id": pm, "name": "طابعة 1", "department": pd, "price": 9, "active": False})
check("stopped machine rejects new entries", pr.call("entries", {**pe, "product": "آخر"})[0] == 400)
check("stopped machine keeps old entries", any(x["machine"] == pm for x in pr.call("entries")[1]))
admin.call("machines", {"id": pm, "name": "طابعة 1", "department": pd, "price": 9, "active": True})
admin.call("departments", {"id": pd, "name": "الطباعة", "unit": "قطعة", "active": False})
check("stopped department rejects new entries", pr.call("entries", {**pe, "product": "ثالث"})[0] == 400)
# emergency entry by admin
ae = {**entry, "date": str(d + datetime.timedelta(days=3)), "product": "طارئ"}
s_, r_ = admin.call("entries", ae); check("admin creates emergency entry", s_ == 200, r_); aid = r_["id"]
e = [x for x in admin.call("entries")[1] if x["id"] == aid][0]; check("flagged emergency, stage 1", e["emergency"] and e["stage"] == 1)
check("admin edits stage-1 entry", admin.call(f"entries/{aid}/edit", {**ae, "grade1": 700})[0] == 200)
check("admin cannot approve it", admin.call(f"entries/{aid}/approve/1", {})[0] == 403)
check("recorder can still submit it", users["rec"].call(f"entries/{aid}/approve/1", {})[0] == 200)
check("emergency logged", any("طارئ" in h["detail"] for h in admin.call(f"entries/{aid}/history")[1]))
check("recorder entries not flagged", not [x for x in admin.call("entries")[1] if x["product"] == "شبشب"][0]["emergency"])
# deductions: peeling not allowed, per-worker insurance, other deductions
dd = {**entry, "date": str(d + datetime.timedelta(days=4)), "product": "خصم", "grade1": 400, "grade2": 100, "peelingDeduction": 100, "otherDeduction": 50.5, "otherNote": "سلفة",
      "workers": [{"name": "أحمد", "percent": 50, "insurance": 200}, {"name": "علي", "percent": 50}]}
s_, r_ = admin.call("entries", dd); check("entry with deductions", s_ == 200, r_); did = r_["id"]
e = [x for x in admin.call("entries")[1] if x["id"] == did][0]
check("gross 4600, deductions 150.5, insurance 200, net 4249.5", (e["value"], e["deductions"], e["insurance"], e["net"]) == (4600, 150.5, 200, 4249.5), e)
sh = {x["name"]: x["amount"] for x in e["shares"]}
check("insurance taken from the insured worker only", sh == {"أحمد": 2074.75 - 200, "علي": 2274.75} or abs(sh["أحمد"] + sh["علي"] - 4249.5) < 0.001 and sh["أحمد"] < sh["علي"], sh)
check("shares add up to net", abs(sum(sh.values()) - e["net"]) < 0.001)
check("negative deduction rejected", admin.call("entries", {**dd, "product": "x1", "peelingDeduction": -1})[0] == 400)
check("deduction larger than value rejected", admin.call("entries", {**dd, "product": "x2", "otherDeduction": 99999})[0] == 400)
check("insurance larger than share rejected", admin.call("entries", {**dd, "product": "x3", "workers": [{"name": "أحمد", "percent": 100, "insurance": 99999}]})[0] == 400)
check("three decimals rejected", admin.call("entries", {**dd, "product": "x4", "otherDeduction": 1.234})[0] == 400)
# edit history is readable Arabic before -> after
h = admin.call(f"entries/{aid}/history")[1]; ed = [x for x in h if x["action"] == "edited"][-1]
check("edit log shows before -> after in Arabic", "درجة أولى: 900 ← 700" in ed["detail"] and ed["actor"] == "admin" and "{" not in ed["detail"], ed)
# administrator override: final approval skipping all stages
check("recorder cannot use admin approval", users["rec"].call(f"entries/{did}/admin-approve", {"reason": "x"})[0] == 403)
check("admin approves skipping every stage", admin.call(f"entries/{did}/admin-approve", {"reason": "تعطل النظام"})[0] == 200)
e = [x for x in admin.call("entries")[1] if x["id"] == did][0]
check("entry final, flagged and named", e["stage"] == 8 and e["adminApproved"] and e["adminApprovedBy"] == "admin" and "مدير النظام" in e["stageName"] and "مشرف التسجيل" in e["adminSkipped"], e)
check("admin approval twice rejected", admin.call(f"entries/{did}/admin-approve", {})[0] == 409)
check("admin approval logged", any(x["action"] == "admin-approved" and "تعطل النظام" in x["detail"] for x in admin.call(f"entries/{did}/history")[1]))
check("admin still cannot use the normal approve", admin.call(f"entries/{did}/approve/8", {})[0] in (403, 409))
# lockout
lk = C(); [lk.call("login", {"name": "master", "password": "bad"}) for _ in range(5)]
check("account lockout", C().call("login", {"name": "master", "password": PW})[0] == 429)
print("FAILURES:", fails); sys.exit(1 if fails else 0)
