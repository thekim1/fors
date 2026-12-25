// The detection rules of Fors 0.17.0 (src/Fors.Domain/Pii/PiiDetector.cs), rewritten for the page, without the filters an administrator can add.
// test/pii.mjs compares them with the original on random texts: run it when the original has changed.
const PII = (() => {
  const is = p => { const re = new RegExp(`^${p}$`, 'u'); return c => c !== undefined && re.test(c); }, L = is('\\p{L}'), Cf = is('\\p{Cf}'), Nd = is('\\p{Nd}'), Zs = is('\\p{Zs}'), No = is('\\p{No}'), Pd = is('[\\p{Pd}\\u2212\\u2043\\u02D7]'), Cs = is('\\p{Cs}');
  const D = c => c >= '0' && c <= '9', U = c => c >= 'A' && c <= 'Z', A = c => D(c) || U(c) || (c >= 'a' && c <= 'z');

  // One form of every text: other digits made 0-9, dashes made '-', blanks made ' ', invisible characters removed.
  const wide = c => c >= '\uFF00' && c <= '\uFFEF', digit = c => { let p = c.charCodeAt(0), n = 0; while (Nd(String.fromCharCode(--p))) n++; return String(n % 10); };
  const one = c => c < '\u0100' ? { '\u00A0': ' ', '\u00B9': '1', '\u00B2': '2', '\u00B3': '3' }[c] ?? c : wide(c) ? c : Pd(c) ? '-' : Zs(c) ? ' ' : Nd(c) ? digit(c) : c;
  const folds = c => c > '\u00FF' && (wide(c) || Pd(c) || Zs(c) || Nd(c) || No(c) || Cf(c) || Cs(c));
  const canonical = t => {
    const all = t.split(''); if (!/[\u00AD\u00BC-\u00BE]/.test(t) && !all.some(c => folds(c) && one(c) === c)) return all.map(one).join('');
    return t.normalize('NFKC').split('').map(c => Cf(c) ? '' : Pd(c) ? '-' : c > '9' && Nd(c) ? digit(c) : c).join('');
  };

  // A word for a personnummer in the 40 characters before a number. "pnr" also ends other words (skåpnr), so there it has to stand alone.
  const LABEL = /personnummer|personnr|persnr|pers\.nr|pers nr|person-nr|person nr|pnr|samordningsnummer|samordningsnr|samordn\.nr|identity number|personal number|personal id/gi;
  const labelled = (s, i, next) => { const w = s.slice(Math.max(0, i - 40), i); let end = -1, m; LABEL.lastIndex = 0; while ((m = LABEL.exec(w))) { const a = m.index; if (!a || !L(w[a - 1]) || !/n/i.test(w[a + 1])) end = a + 3; LABEL.lastIndex = a + 1; } return end >= 0 && !(next && /[0-9]/.test(w.slice(end))); };

  // A birth date and four digits. The usual ways of writing one count whatever the check digit is; the others need a right one, or a word before it.
  const days = (y, m) => new Date(Date.UTC(y, m, 0)).getUTCDate(), luhn = d => [...d].reduce((t, c, i) => { const n = i % 2 ? +c : c * 2; return t + (n > 9 ? n - 9 : n); }, 0) % 10 === 0;
  const kind = d => { const t = d.slice(-10), yy = +t.slice(0, 2), mm = +t.slice(2, 4); let dd = +t.slice(4, 6), k = 'PERSONNUMMER'; if (dd > 60) { dd -= 60; k = 'SAMORDNINGSNUMMER'; } return mm < 1 || mm > 12 || dd < 1 ? null : (d.length === 12 ? dd <= days(+d.slice(0, 4), mm) : dd <= days(1900 + yy, mm) || dd <= days(2000 + yy, mm)) ? k : null; };
  const person = (s, i, run) => {
    if (![2, 4, 6, 8, 10, 12].includes(run) || (run % 4 === 0 && !/^(18|19|20)/.test(s.substr(i, 2)))) return null;
    let d = s.substr(i, run), n = run, usual = run !== 10;
    if (run < 5) { const m = /^([- /.])(\d\d)\1(\d\d)/.exec(s.substr(i + n, 6)); if (!m) return null; d += m[2] + m[3]; n += 6; usual = false; }
    if (run < 10) {
      const rest = s.substr(i + n, 12), [gap, blank] = /^([ \t\n\r]{0,3})(?:[-+_/][ \t\n\r]{0,3})?/.exec(rest), four = /^\d{4}(?!\d)/.exec(rest.slice(gap.length));
      if (!four || (gap === blank && /[\n\r]/.test(gap))) return null;
      if (!['-', '+', ' ', ' - ', ' -', '- ', ' + '].includes(gap)) usual = false; d += four[0]; n += gap.length + 4;
    }
    const k = kind(d); return (k ? usual || luhn(d.slice(-10)) || labelled(s, i) : labelled(s, i, true)) ? { a: i, b: i + n, k: k || 'PERSONNUMMER', usual } : null;
  };

  const at = (re, s, i) => { re.lastIndex = i; return re.exec(s)?.[0].length || 0; };
  const IBAN = /[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?(?![A-Za-z0-9])/y, iban = v => { v = v.replaceAll(' ', ''); if (v.length < 15 || v.length > 34) return false; let r = 0; for (const c of v.slice(4) + v.slice(0, 4)) r = D(c) ? (r * 10 + +c) % 97 : (r * 100 + c.charCodeAt(0) - 55) % 97; return r === 1; };

  // A phone number has to look like one where it stands: not a date, a decimal or part of a longer id.
  const PHONE = /(?:(?:\+46|0046)[ -]?\(?0?\)?[ -]?[1-9]\d{0,2}|0(?:[1-9]\d{1,2}|[78]))\)?[ /-]?\d{2,3}(?:[ -]?\d{2,3}){1,3}(?!\d)/y, CALL = /tel|tfn|ring|phone|mobil|växel| nummer|numret|fax|sms|call|kontakt|nås/i;
  const inId = (s, a, b) => { for (let i = a - 1; A(s[i]); i--) if (D(s[i])) return true; for (let i = b; A(s[i]); i++) if (D(s[i])) return true; return false; };
  const phone = (s, i, n) => {
    const v = s.substr(i, n), c = v.replace(/\D/g, '').length, b = s[i - 1], e = s[i + n]; if (v[0] === '+' || v.startsWith('0046')) return c >= 9 && c <= 13;
    if (c < 8 || c > 10 || (v[1] === '7' && !D(v[2]) && c !== 10) || (/^[.:-]$/.test(b) && /^[0-9A-Fa-f]$/.test(s[i - 2])) || (/^[.:]$/.test(e) && D(s[i + n + 1])) || inId(s, i, i + n)) return false;
    if (n === 10 && !D(v[2]) && v[2] === v[5] && /^(19|20)/.test(v.slice(6)) && +v.slice(3, 5) <= 12) return false;
    return /\D/.test(v) || (c === 10 && v[1] === '7') || CALL.test(s.slice(Math.max(0, i - 40), i));
  };

  const W = '(?![\\u{10000}-\\u{10FFFF}])[\\p{L}\\p{Mn}\\p{Nd}\\p{Pc}]', EMAIL = new RegExp(`(?<!${W}|[.%+\\-])[A-Za-z0-9._%+\\-]{1,64}@[A-Za-z0-9.\\-]{1,253}\\.[A-Za-z]{2,24}(?!${W})`, 'gu');
  const find = s => {
    const people = [], ibans = [], phones = [], hit = []; let pe = 0, ie = 0, fe = 0;
    for (const { 0: run, index: i } of s.matchAll(/[0-9]+/g)) {
      const b = s[i - 1], p = person(s, i, run.length), plus = b === '+', j = plus ? i - 1 : i; let n;
      if (p && i >= pe) { people.push(p); pe = p.b; } else if (p?.usual && p.b > pe) { const f = people.at(-1); f.b = pe = p.b; f.k = p.k; } // two that run into each other become one
      if (U(b) && i - 2 >= ie && U(s[i - 2]) && !A(s[i - 3]) && (n = at(IBAN, s, i - 2))) { ie = i - 2 + n; if (iban(s.substr(i - 2, n))) ibans.push({ a: i - 2, b: ie, k: 'IBAN' }); }
      if (j >= fe && (plus ? run[0] === '4' && s[i - 2] !== '+' && !D(s[i - 2]) : run[0] === '0') && (n = at(PHONE, s, j))) { fe = j + n; if (phone(s, j, n)) phones.push({ a: j, b: fe, k: 'TELEFON' }); }
    }
    const mail = [...s.matchAll(EMAIL)].filter(m => !/^git@|\.(png|jpe?g|gif|svg|webp)$/i.test(m[0])).map(m => ({ a: m.index, b: m.index + m[0].length, k: 'E-POST' }));
    for (const x of [...people, ...ibans, ...mail, ...phones]) if (!hit.some(h => x.a < h.b && h.a < x.b)) hit.push({ a: x.a, b: x.b, k: x.k });
    return hit.sort((x, y) => x.a - y.a);
  };
  return { canonical, find };
})();
