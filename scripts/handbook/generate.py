#!/usr/bin/env python3
"""Writes the handbook's generated reference, and the skeletons of its page files (handbook/README.md).

The reference files in handbook/reference/ are written from the code they describe: the Needs attention items, the roles,
the Settings sections and the security events. A source whose shape is not what its reader expects stops the run with a
message naming the source: a table is never written short or empty. The page files of handbook/pages/ are written by
people; `--pages` writes the skeleton of a missing one.

There is no bundle to build: the admin API's project copies the handbook and the docs/ pages Help shows into its output,
and the admin API lists them when it starts.

Usage:
  python3 -I scripts/handbook/generate.py           write handbook/reference/*.md
  python3 -I scripts/handbook/generate.py --check   exit 1 naming each generated file that is stale
  python3 -I scripts/handbook/generate.py --pages [ROUTE ...]
                                                    write the skeleton of each page file that does not exist yet, or only
                                                    of the named routes; an existing file is never overwritten
"""

import importlib.util
import re
import sys
from dataclasses import dataclass
from fnmatch import fnmatch
from pathlib import Path
from xml.etree import ElementTree

sys.dont_write_bytecode = True

_spec = importlib.util.spec_from_file_location("handbook_sources", Path(__file__).resolve().parent / "sources.py")
S = importlib.util.module_from_spec(_spec)
sys.modules["handbook_sources"] = S
_spec.loader.exec_module(S)

ROOT = S.ROOT
HANDBOOK = ROOT / "handbook"
REFERENCE = HANDBOOK / "reference"

# The release the handbook first ships in (front matter `since` of the generated files and of new skeletons).
SINCE = "0.18.0"

ADMIN_UI = "src/admin-ui/src"
LABELS = f"{ADMIN_UI}/utils/labels.ts"
ATTENTION = f"{ADMIN_UI}/utils/attention.ts"
SETTINGS_PAGE = f"{ADMIN_UI}/components/settings/settingsPage.ts"
SETTINGS_VIEW = f"{ADMIN_UI}/views/SettingsView.vue"
ROUTER = f"{ADMIN_UI}/router/index.ts"
NAV = f"{ADMIN_UI}/router/nav.ts"
ATTENTION_KINDS = "src/Fors.AdminApi/Attention/AttentionContracts.cs"
POLICIES = "src/Fors.AdminApi/Security/AdminPolicies.cs"
ROLES = "src/Fors.AdminApi/Security/AdminRoles.cs"
AUTHENTICATION = "src/Fors.AdminApi/Security/AdminAuthentication.cs"
SETTINGS_ENDPOINTS = "src/Fors.AdminApi/Settings/SettingsEndpoints.cs"
SETTINGS_CONTRACTS = "src/Fors.AdminApi/Settings/SettingsContracts.cs"
SECURITY_EVENTS = "src/Fors.Infrastructure/Security/SecurityEvents.cs"
ADMIN_API_PROJECT = "src/Fors.AdminApi/Fors.AdminApi.csproj"

# A page any signed-in user may open: the router asks for no role, and there is no policy to name.
SIGNED_IN = "signed-in"

# The router's pages without a page file: before sign-in, a refusal, a wrong address, and Help itself.
ROUTES_WITHOUT_PAGE = {"setup", "forbidden", "not-found", "help"}


class Ts:
    """The parsed TypeScript sources, read once."""

    def __init__(self):
        self._tokens = {}

    def tokens(self, rel: str) -> list:
        if rel not in self._tokens:
            self._tokens[rel] = S.ts_tokens(S.read(rel), rel)
        return self._tokens[rel]

    def export(self, rel: str, name: str):
        return S.ts_export(self.tokens(rel), name, rel)


@dataclass
class Ref:
    """One generated reference file: its name, front matter and the function that writes its sections."""
    name: str
    title: str
    policy: str
    topics: list
    also: list
    sources: list
    lead: str
    build: object


def literal(text: str) -> str:
    """A text of the UI in Markdown: its own asterisks are not marks."""
    return text.replace("*", "\\*")


def quoted(text: str) -> str:
    return "“" + literal(text).replace("“", '"').replace("”", '"') + "”"


def listed(items: list[str], last: str = "and") -> str:
    return items[0] if len(items) == 1 else f"{', '.join(items[:-1])} {last} {items[-1]}"


def front_matter(ref: Ref) -> str:
    def flow(items):
        return "[" + ", ".join(items) + "]"
    return "\n".join([
        "---", f"title: {ref.title}", "kind: reference", f"policy: {ref.policy}", f"topics: {flow(ref.topics)}",
        f"also: {flow(ref.also)}", f"since: {SINCE}", "generated: true", f"sources: {flow(ref.sources)}", "---", ""])


def render(ref: Ref, ts: Ts) -> str:
    sections = ref.build(ts)
    if not sections:
        raise S.SourceError(ref.sources[0], f"no rows for {ref.name}.md")
    out = [front_matter(ref), f"# {ref.title}", "", ref.lead, ""]
    for heading, body in sections:
        out += [f"## {heading}", "", body.strip(), ""]
    return "\n".join(out).rstrip("\n") + "\n"


# ---------- Needs attention ----------

# How an item's own values read in the reference, where their name in the code would not say it.
ATTENTION_NAMES = {
    "context": "provider", "failing": "routes and rules", "names": "models", "alert": "amounts", "scope": "key, team or department",
    "expiresAt": "date and time", "retiresOn": "date", "message": "reason", "thresholdPercent": "percent",
}


def attention_kinds() -> list[tuple[str, str]]:
    """The AttentionKind members in order, each with its summary; what the API's own fields hold is left out."""
    body = S.cs_block(S.read(ATTENTION_KINDS), r"\benum AttentionKind\b", ATTENTION_KINDS)
    out = []
    for summary, name in re.findall(r"/// <summary>(.*?)</summary>\s*(\w+),", body):
        text = re.sub(r";?\s*`Message`[^.;]*", "", S.plain(summary))
        text = " ".join(t for t in re.split(r"(?<=\.)\s+", text) if not t.startswith("`"))
        out.append((name, re.sub(r"`(\w+)`", lambda m: m.group(1).lower(), text)))
    if len(out) != body.count("<summary>") or not out:
        raise S.SourceError(ATTENTION_KINDS, "an AttentionKind member without a summary, or a form the reader does not know")
    return out


def build_attention(ts: Ts):
    views = S.ts_const(ts.tokens(ATTENTION), "VIEWS", ATTENTION)
    if not isinstance(views, dict):
        raise S.SourceError(ATTENTION, "VIEWS is not an object literal")

    def table(name: str) -> list[str] | None:
        if not re.fullmatch(r"[A-Z][A-Z_]+", name):
            return None
        return list(S.string_map(ts.export(LABELS, name), LABELS, name).values())

    sections = [("What is Needs attention?",
                 "*Needs attention* on *Overview* lists what a gateway admin or a department admin has to look at: a provider "
                 "that rejects its credential, a route that fails, a budget that has passed a threshold, a key that expires "
                 "soon. Items that make requests fail now come first. An item goes away by itself when its cause is gone. "
                 "A budget alert also goes away when someone acknowledges it, and a model that is no longer offered when someone "
                 "chooses *Keep as it is*. Each section here is one kind of item. A word in "
                 "braces, such as {models}, is filled in with the name or figure the item is about.")]
    for kind, summary in attention_kinds():
        if not isinstance(views.get(kind), S.Opaque):
            raise S.SourceError(ATTENTION, f"VIEWS has no function for {kind} ({ATTENTION_KINDS})")
        tokens = views[kind].tokens
        label, body = S.property_tokens(tokens, "label"), S.property_tokens(tokens, "body")
        actions = list(dict.fromkeys(tokens[i + 2][1] for i in range(len(tokens) - 2)
                                     if tokens[i:i + 2] == [("id", "action"), ("p", ":")]))
        if not label or label[0][0] != "str" or not body or not actions:
            raise S.SourceError(ATTENTION, f"VIEWS.{kind} has no label, body or action the reader can read")
        name = label[0][1]
        names = ATTENTION_NAMES | ({"context": "team"} if kind == "KeyExpiring" else {})
        texts = [t.strip() for t in S.text_variants(body, names, table) if t.strip()]
        text = f"The *Needs attention* item *{name}* means: {summary[0].lower()}{summary[1:]}\n\n"
        text += f"It reads {quoted(texts[0])}" if len(texts) == 1 else \
            "It reads one of:\n\n" + "\n".join(f"- {quoted(t)}" for t in texts)
        text += f"\n\nIts button is {listed([f'*{a}*' for a in actions], 'or')}."
        sections.append((name, text))
    return sections


# ---------- Roles ----------

def policy_roles() -> dict[str, list[str]]:
    """Each policy's name → the roles it lets in, as the admin API sets them up."""
    names = {c.name: c.value for c in S.cs_consts(POLICIES, "AdminPolicies")}
    roles = {c.name: c.value for c in S.cs_consts(ROLES, "AdminRoles")}
    out = {}
    for policy, body in re.findall(r"AddPolicy\(AdminPolicies\.(\w+), p => p\.RequireRole\(([^)]*)\)\)", S.read(AUTHENTICATION)):
        out[names[policy]] = [roles[r] for r in re.findall(r"AdminRoles\.(\w+)", body)]
    if "admin" not in out or not all(out.values()):
        raise S.SourceError(AUTHENTICATION, "no AddPolicy(AdminPolicies.X, p => p.RequireRole(AdminRoles.Y, ...)) calls")
    return out


def role_labels(ts: Ts) -> dict[str, dict[str, str]]:
    roles = ts.export(LABELS, "ROLE")
    if not isinstance(roles, dict) or not all(isinstance(r, dict) and r.get("label") and r.get("description") for r in roles.values()):
        raise S.SourceError(LABELS, "ROLE is not { role: { label, description } }")
    return roles


def build_roles(ts: Ts):
    roles, policies = role_labels(ts), policy_roles()
    pages: dict[str, list[str]] = {role: [] for role in roles}
    for route in router_routes(ts):
        for role in roles:
            if route.name not in ROUTES_WITHOUT_PAGE and (route.policy == SIGNED_IN or role in policies[route.policy]):
                pages[role].append(route.title)
    titles = list(dict.fromkeys(t for held in pages.values() for t in held))
    sections = [("What is a role?",
                 "A role decides which pages of the admin console a person can open and what they can change there. People get "
                 "their role from the identity provider they sign in with, never in the admin console. A person can have "
                 f"several roles and then gets what each of them gives. The roles are {listed([f'*{r['label']}*' for r in roles.values()])}. "
                 "*Your access* in the menu under your name shows your own.")]
    for role, text in roles.items():
        where = {"gateway-admin": "", "team-admin": " It covers only the teams the sign-in names, and gives no page with usage or costs."}.get(
            role, " It covers only the departments the sign-in names.")
        sections.append((f"What can a {text['label'].lower()} do?",
                         f"The role *{text['label']}* is called `{role}` at the identity provider. In short: {text['description'][0].lower()}{text['description'][1:]}{where} "
                         f"It opens the pages {listed([f'*{t}*' for t in pages[role]])}."))
    table = ["| Page | " + " | ".join(r["label"] for r in roles.values()) + " |", "|---|" + "---|" * len(roles)]
    table += [f"| {t} | " + " | ".join("Yes" if t in pages[r] else "No" for r in roles) + " |" for t in titles]
    sections.append(("Which role opens which page?",
                     "A page that a role cannot open is not in that person's menu, and its address shows *No access*.\n\n" + "\n".join(table)))
    names = {"admin": "Gateway-wide settings, providers, models, routes and rules", "manage": "Departments' teams and budgets",
             "read": "Usage, costs and incidents", "manage-keys": "Keys", "list-teams": "The list of teams",
             "any-role": "Help"}
    table = ["| Policy | Used for | Roles |", "|---|---|---|"]
    for policy, held in policies.items():
        if policy not in names:
            continue
        table.append(f"| `{policy}` | {names[policy]} | {', '.join(roles[r]['label'] for r in held)} |")
    sections.append(("Which policies does the admin API check?",
                     "The admin API checks a policy for every request, so hiding a page is never the only protection. A handbook page's "
                     "`policy` is the one its page in the console needs.\n\n" + "\n".join(table)))
    return sections


# ---------- Settings ----------

# The settings endpoints whose path is not the id of their section on the page.
SETTINGS_PATHS = {"network": "trusted-proxies", "request-log": "request-logging"}


def number(value: str) -> str:
    v = value.replace("_", "")
    if m := re.fullmatch(r"(\d+)\s*\*\s*(\d+)", v):
        v = str(int(m.group(1)) * int(m.group(2)))
    return f"{int(v):,}"


def constant(expression: str, source: str) -> str | None:
    """`Class.Const` (or a literal) as a number for a reader; None for int.MaxValue."""
    e = expression.strip()
    if re.fullmatch(r"[\d_]+", e):
        return number(e)
    if e == "int.MaxValue":
        return None
    m = re.fullmatch(r"(\w+)\.(\w+)", e)
    for path in sorted((ROOT / "src").rglob("*.cs")) if m else []:
        if {"obj", "bin"} & set(path.parts):
            continue
        text = path.read_text(encoding="utf-8")
        if re.search(rf"\b(class|record|struct) {m.group(1)}\b", text) and (
                c := re.search(rf"const int {m.group(2)} = ([\d_* ]+);", text)):
            return number(c.group(1))
    raise S.SourceError(source, f"cannot read the limit {expression!r}")


def request_limits(record: str) -> list[tuple[str, str]]:
    """The limits the attributes of a request record set, as (JSON name, limit)."""
    for path in sorted((ROOT / "src/Fors.AdminApi").rglob("*.cs")):
        text = path.read_text(encoding="utf-8")
        if m := re.search(rf"\brecord {record}\((.*?)\)\s*:", text, re.S):
            break
    else:
        raise S.SourceError(SETTINGS_ENDPOINTS, f"no record {record}")
    source = path.relative_to(ROOT).as_posix()
    out = []
    if base := re.match(r"\s*(\w+Request)\(", text[m.end():]):
        out += request_limits(base.group(1)) if base.group(1) not in ("AdminRequest", "EditRequest") else []
    for attributes, type_, name in re.findall(r"\[property: ((?:[^\[\]]|\[[^\]]*\])*)\]\s*([\w<>?\[\]]+)\s+(\w+)", m.group(1)):
        json_name = name[0].lower() + name[1:]
        if r := re.search(r"Range\(([^,]+),\s*([^)]+)\)", attributes):
            low, high = constant(r.group(1), source), constant(r.group(2), source)
            out.append((json_name, f"from {low} to {high}" if high else f"at least {low}"))
        elif r := re.search(r"(?:MaxLength|StringLength)\(([^)]+)\)", attributes):
            out.append((json_name, f"at most {constant(r.group(1), source)} {'characters' if type_.startswith('string') else 'entries'}"))
    return out


def settings_components() -> dict[str, str]:
    """Section id → the component SettingsView shows for it (`v-else` is the one section no other branch names)."""
    script, template = S.vue_parts(SETTINGS_VIEW)
    imports = dict(re.findall(r"import (\w+Section) from '@/([^']+)'", script))
    out, last = {}, None
    for component, condition in re.findall(r"<(\w+Section)\b([^>]*)", template):
        if m := re.search(r"current\.id === '([\w-]+)'", condition):
            out[m.group(1)] = f"{ADMIN_UI}/{imports[component]}"
        else:
            last = f"{ADMIN_UI}/{imports[component]}"
    return out | {"": last}


def settings_sections(ts: Ts) -> list[dict]:
    groups = ts.export(SETTINGS_PAGE, "SETTINGS_GROUPS")
    if not isinstance(groups, list) or not all(isinstance(g, dict) and g.get("sections") for g in groups):
        raise S.SourceError(SETTINGS_PAGE, "SETTINGS_GROUPS is not a list of { label, sections }")
    components = settings_components()
    sections = [{**s, "group": g["label"], "view": components.get(s["id"], components[""])} for g in groups for s in g["sections"]]
    unnamed = [s["id"] for s in sections if s["id"] not in components]
    if len(unnamed) != 1:
        raise S.SourceError(SETTINGS_VIEW, f"expected one section without a branch of its own (v-else), got {unnamed}")
    return sections


def build_settings(ts: Ts):
    sections = settings_sections(ts)
    limits: dict[str, list[tuple[str, str]]] = {}
    for path, record in re.findall(r'settings\.MapPut\("/([\w/-]+)", \((\w+) input', S.read(SETTINGS_ENDPOINTS)):
        section = SETTINGS_PATHS.get(path.split("/")[0], path.split("/")[0])
        if section not in {s["id"] for s in sections}:
            raise S.SourceError(SETTINGS_ENDPOINTS, f"PUT {path} belongs to no section of {SETTINGS_PAGE}")
        limits.setdefault(section, []).extend(request_limits(record))
    if not limits:
        raise S.SourceError(SETTINGS_ENDPOINTS, "no settings.MapPut calls")
    groups = list(dict.fromkeys(s["group"] for s in sections))
    out = [("Where are the settings?",
            "*Settings* in the menu holds what applies to the whole gateway. Only a gateway admin can open it. The sections are "
            f"grouped as {listed([f'*{g}*' for g in groups])}. Each section has an address of its own and is saved on its own.")]
    for s in sections:
        body = f"The section *{s['label']}* is under *{s['group']}* on the *Settings* page, at `/settings/{s['id']}`. {s['description']}"
        fields = []
        for e in S.vue_template(s["view"]).elements:
            if e.tag in FIELD_TAGS and (label := e.attributes.get("label")):
                hint = e.attributes.get("hint") or e.attributes.get("description") or ""
                fields.append(f"- *{label}*" + (f": {literal(hint)}" if hint else ""))
        if fields:
            body += "\n\nIts fields:\n\n" + "\n".join(dict.fromkeys(fields))
        if limits.get(s["id"]):
            body += "\n\nThe admin API accepts " + listed([f"`{n}` {limit}" for n, limit in dict.fromkeys(limits[s["id"]])]) + "."
        out.append((s["label"], body))
    return out


# ---------- Security events ----------

def build_security_events(ts: Ts):
    text = S.read(SECURITY_EVENTS)
    category = re.search(r'const string Category = "([^"]+)"', text)
    events = re.findall(
        r'((?:[ \t]*///[^\n]*\n)*)[ \t]*\[LoggerMessage\((\d+), LogLevel\.(\w+),\s*"((?:\\.|[^"\\])*)",\s*EventName = "([\w.]+)"\)\]', text)
    if not category or not events or len(events) != text.count("[LoggerMessage("):
        raise S.SourceError(SECURITY_EVENTS, "a [LoggerMessage] of a form the reader does not know")
    sections = [("What is a security event?",
                 "A security event is a log record that the services write for the organisation's security monitoring (a SIEM), under "
                 f"the log category `{category.group(1)}`, with a number and a name that never change. "
                 "[Security events and data for other teams](../../docs/security-events.md) says how to collect them and which "
                 "alerts to set up, and [data access](../../docs/data-access.md) what each one carries.")]
    for doc, number_, level, message, name in sorted(events, key=lambda e: int(e[1])):
        summary = re.search(r"<summary>(.*?)</summary>", " ".join(line.strip().lstrip("/").strip() for line in doc.splitlines()), re.S)
        why = f" {S.plain(summary.group(1))}" if summary else ""
        sections.append((f"{number_} {name}",
                         f"The security event {number_}, `{name}`, has the level {level}.{why} Its log line reads {quoted(message)}, where "
                         "each word in braces is a field of the record."))
    return sections


REFS = [
    Ref("attention", "Needs attention items", "manage", ["overview", "alerts"],
        ["behöver åtgärdas", "varning", "larm", "varningar på översikten"], [ATTENTION, ATTENTION_KINDS],
        "Every kind of item under Needs attention on the Overview page: what it means, what it says and where it leads.", build_attention),
    Ref("roles", "Roles and what they can open", SIGNED_IN, ["roles", "access"],
        ["behörighet", "roller", "rättigheter", "åtkomst", "vem får göra vad"], [LABELS, AUTHENTICATION, ROUTER],
        "The four roles of the admin console, the pages each can open and the policies behind them.", build_roles),
    Ref("security-events", "Security events by number", "admin", ["security", "siem"],
        ["säkerhetshändelser", "säkerhetslogg", "loggning", "övervakning"], [SECURITY_EVENTS],
        "The security events the services log for security monitoring, by number and name.", build_security_events),
    Ref("settings", "Settings by section", "admin", ["settings"], ["inställningar", "konfiguration", "gränsvärden"],
        [SETTINGS_PAGE, SETTINGS_VIEW, SETTINGS_CONTRACTS],
        "Every section of the Settings page: what it is for, its fields and the limits the admin API sets.", build_settings),
]


# ---------- Page files ----------

FIELD_TAGS = {"textfield", "textareafield", "selectfield", "checkfield", "pickfield", "segmentedcontrol", "formfield", "uiswitch",
              "addresslistfield"}


@dataclass
class Route:
    """A page of the router: its name, title, the policy that opens it and the component it shows."""
    name: str
    title: str
    policy: str
    view: str
    address: str


@dataclass
class PageSpec:
    """A page file the router asks for: its file name, `route` in the front matter, address in the console, title, policy
    and component."""
    path: str
    route: str
    address: str
    title: str
    policy: str
    view: str


def nav_policies(ts: Ts) -> dict[str, str]:
    """nav.ts's role lists (GATEWAY_ADMIN, ...) → the policy with the same roles."""
    by_roles = {frozenset(roles): policy for policy, roles in reversed(policy_roles().items())}
    lists, out = {}, {}
    for name in dict.fromkeys(re.findall(r"^export const ([A-Z_]+): Role\[\]", S.read(NAV), re.M)):
        roles = []
        for item in ts.export(NAV, name):
            roles += [item] if isinstance(item, str) else lists[item.tokens[-1][1]]
        lists[name] = roles
        if frozenset(roles) not in by_roles:
            raise S.SourceError(NAV, f"{name} has the roles of no policy of {AUTHENTICATION}")
        out[name] = by_roles[frozenset(roles)]
    return out


def router_routes(ts: Ts) -> list[Route]:
    routes = ts.export(ROUTER, "routes")
    policies = nav_policies(ts)
    out = []
    for r in routes if isinstance(routes, list) else []:
        if not isinstance(r, dict) or "redirect" in r:
            continue
        meta = r.get("meta") or {}
        view = next((v for kind, v in r["component"].tokens if kind == "str"), "") if isinstance(r.get("component"), S.Opaque) else ""
        if not r.get("name") or not meta.get("title") or not view.startswith("@/"):
            raise S.SourceError(ROUTER, f"a route without a name, title or component: {r.get('path')}")
        roles = meta.get("roles")
        policy = policies[roles.tokens[0][1]] if isinstance(roles, S.Opaque) else "read" if "readsUsage" in meta else SIGNED_IN
        out.append(Route(r["name"], meta["title"], policy, f"{ADMIN_UI}/{view[2:]}", re.sub(r"/:.*", "", r["path"]) or "/"))
    if len(out) < 10:
        raise S.SourceError(ROUTER, "found too few routes; has their form changed?")
    return out


def view_tabs(route: Route) -> list[tuple[str, str]]:
    """The tabs a view keeps in `?tab=`, as (id, label): the `value` and `label` of its `tabs` list."""
    script, template = S.vue_parts(route.view)
    if "<UiTabs" not in template:
        return []
    block = re.search(r"^const tabs\b.*?^\]", script, re.M | re.S)
    tabs = re.findall(r"value: '([\w-]+)'(?: as const)?, label: ['`]([^'`$(]+)", block.group(0)) if block else []
    if not tabs:
        raise S.SourceError(route.view, "UiTabs without a `const tabs` list of { value, label }")
    return [(tab, label.strip()) for tab, label in tabs]


def page_specs(ts: Ts | None = None) -> list[PageSpec]:
    """The page files the console asks for: one per page, per tab (`usage?tab=requests`) and per section of Settings
    (`settings/retention`)."""
    ts = ts or Ts()
    out = []
    for route in router_routes(ts):
        if route.name in ROUTES_WITHOUT_PAGE:
            continue
        if route.name == "settings":
            out += [PageSpec(f"pages/settings-{s['id']}.md", f"settings/{s['id']}", f"{route.address}/{s['id']}", f"Settings, {s['label']}", route.policy, s["view"])
                    for s in settings_sections(ts)]
        elif tabs := view_tabs(route):
            out += [PageSpec(f"pages/{route.name}-{tab}.md", f"{route.name}?tab={tab}", f"{route.address}?tab={tab}", f"{route.title}, {label} tab",
                             route.policy, route.view)
                    for tab, label in tabs]
        else:
            out.append(PageSpec(f"pages/{route.name}.md", route.name, route.address, route.title, route.policy, route.view))
    return out


def page_items(view: str) -> list[tuple[str, str]]:
    """The fields, buttons and columns a view and the page's own components show, as (kind, text), one level deep."""
    script, _ = S.vue_parts(view)
    imports = [f"{ADMIN_UI}/{p}" for p in re.findall(r"^import \w+ from '@/(components/(?!ui/|layout/)[^']+\.vue)'", script, re.M)]
    found = []
    for rel in dict.fromkeys([view, *imports]):
        script, _ = S.vue_parts(rel)
        found += [("column", label) for label in re.findall(r"\{ key: '\w+', label: '([^']+)'", script)]
        for e in S.vue_template(rel).elements:
            text = " ".join(e.text.split())
            if e.tag in FIELD_TAGS and e.attributes.get("label"):
                found.append(("field", e.attributes["label"]))
            elif e.tag == "uibutton" and text and "…" != text:
                found.append(("action", text))
    return list(dict.fromkeys(found))


_ITEM_TODO = {
    "field": "TODO: what it means, its default, its limits and who may change it.",
    "action": "TODO: what it does, when it is offered, what happens after it and who may use it.",
    "column": "TODO: what the column shows.",
}


def skeleton(spec: PageSpec, ts: Ts) -> str:
    """A page file's skeleton: front matter, the fixed sections, and one `###` per item of the page, each a TODO."""
    roles = role_labels(ts)
    who = "every signed-in user" if spec.policy == SIGNED_IN else listed([roles[r]["label"] for r in policy_roles()[spec.policy]])
    out = ["---", f"title: {spec.title}", "kind: page", f"route: {spec.route}", f"policy: {spec.policy}",
           f"topics: [{re.split('[?/]', spec.route)[0]}]", "also: []", f"since: {SINCE}", "generated: false", "---", "",
           f"# {spec.title}", "", "## What it is for", "", "TODO: what the page is for, in the user's words.", "",
           "## Who sees it", "", f"TODO: who may change what. It opens for the policy `{spec.policy}`: {who}.", "", "## What is on it", ""]
    for kind, text in page_items(spec.view):
        out += [f"### {text.rstrip('.:…').strip()}", "", _ITEM_TODO[kind], ""]
    out += ["## What you can do here", "", "TODO: the tasks, as numbered steps.", "", "## When something looks wrong", "",
            "TODO: the symptoms and what to do.", "", "## Related", "", "TODO: links to the related pages and reference.", ""]
    return "\n".join(out)


def write_skeletons(routes: list[str]) -> list[str]:
    ts, written = Ts(), []
    for spec in page_specs(ts):
        path = HANDBOOK / spec.path
        if not path.exists() and (not routes or spec.route in routes):
            write_text(path, skeleton(spec, ts))
            written.append(f"handbook/{spec.path}")
    return written


# ---------- The files Help shows ----------

def bundle_sources() -> set[str]:
    """The repository paths of the files Help shows, as the admin API's project copies them (its items linked under
    handbook\\)."""
    out = set()
    for item in ElementTree.fromstring(S.read(ADMIN_API_PROJECT)).iter("None"):
        if not item.get("Link", "").startswith("handbook\\"):
            continue
        patterns, excluded = ([p.replace("\\", "/").removeprefix("../../") for p in item.get(a, "").split(";") if p]
                              for a in ("Include", "Exclude"))
        for pattern in patterns:
            for path in ROOT.glob(pattern):
                rel = path.relative_to(ROOT).as_posix()
                if path.is_file() and not any(fnmatch(rel, e) for e in excluded):
                    out.add(rel)
        for name in excluded:
            if not any(ROOT.glob(name)):
                raise S.SourceError(ADMIN_API_PROJECT, f"leaves out {name}, which does not exist")
    if not any(p.startswith("docs/") for p in out) or not any(p.startswith("handbook/") for p in out):
        raise S.SourceError(ADMIN_API_PROJECT, "no items linked under handbook\\ from handbook/ and docs/")
    return out


def generate() -> dict[str, str]:
    """The generated reference: path in handbook/ → text."""
    ts = Ts()
    return {f"reference/{r.name}.md": render(r, ts) for r in REFS}


def stale() -> list[str]:
    """The generated files that differ from what generate() writes, and files in reference/ that it does not write."""
    generated = generate()
    out = []
    for rel, text in generated.items():
        path = HANDBOOK / rel
        if not path.is_file() or path.read_text(encoding="utf-8").replace("\r\n", "\n") != text:
            out.append(f"handbook/{rel}")
    for path in sorted(REFERENCE.glob("*")):
        if f"reference/{path.name}" not in generated:
            out.append(f"handbook/reference/{path.name} (not generated: remove it)")
    return out


def write_text(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8", newline="\n")


def main(argv: list[str]) -> int:
    try:
        if argv == ["--check"]:
            files = stale()
            for f in files:
                print(f"{f}: stale; run python3 -I scripts/handbook/generate.py")
            print(f"{len(files)} stale")
            return 1 if files else 0
        if argv[:1] == ["--pages"]:
            written = write_skeletons(argv[1:])
            for path in written:
                print(f"Wrote the skeleton {path}")
            print(f"{len(written)} page skeletons written")
            return 0
        if argv:
            print(__doc__)
            return 2
        generated = generate()
        for rel, text in generated.items():
            write_text(HANDBOOK / rel, text)
        print(f"Wrote {len(generated)} reference files")
        return 0
    except S.SourceError as e:
        print(f"error: {e}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
