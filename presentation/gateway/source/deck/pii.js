// The detection rules of Fors 0.16.0 (src/Fors.Domain/Pii/PiiDetector.cs), rewritten for the page. Compared with the original on random texts by pii-compare.
const PII = (() => {
  const W = '[\\p{L}\\p{Mn}\\p{Nd}\\p{Pc}', nd = /^\p{Nd}$/u, days = (y, m) => { const d = new Date(0); d.setUTCFullYear(y, m, 0); return d.getUTCDate(); };
  const digit = c => { let p = c.charCodeAt(0), n = 0; while (nd.test(String.fromCharCode(p - 1))) { p--; n++; } return n % 10; };
  const canonical = s => !/[\u00A0\u00AD\u00B2\u00B3\u00B9\u00BC-\u00BE\uFF00-\uFFEF]|(?![\x00-\xFF])[\p{Cf}\p{Pd}\p{Nd}\p{No}\p{Zs}\u{10000}-\u{10FFFF}\p{Cs}]/u.test(s) ? s : s.normalize('NFKC').replace(/(?![\u{10000}-\u{10FFFF}])\p{Cf}/gu, '').replace(/(?![\u{10000}-\u{10FFFF}])\p{Pd}/gu, '-').replace(/(?![0-9\u{10000}-\u{10FFFF}])\p{Nd}/gu, digit);
  const luhn = s => { let t = 0; for (let i = 0; i < 10; i++) { let d = +s[i]; if (i % 2 === 0) { d *= 2; if (d > 9) d -= 9; } t += d; } return t % 10 === 0; };
  const person = m => { let [, c, yy, mm, dd, sep, num, chk] = m, k = 'PERSONNUMMER'; if (!c && !sep && !luhn(yy + mm + dd + num + chk)) return null; yy = +yy; mm = +mm; dd = +dd; if (dd > 60) { dd -= 60; k = 'SAMORDNINGSNUMMER'; } if (mm < 1 || mm > 12 || dd < 1) return null; return (c ? dd <= days(c * 100 + yy, mm) : dd <= days(1900 + yy, mm) || dd <= days(2000 + yy, mm)) ? k : null; };
  const iban = v => { v = v.replaceAll(' ', ''); if (v.length < 15 || v.length > 34) return null; let r = 0; for (const c of v.slice(4) + v.slice(0, 4)) { const n = c <= '9' ? +c : c.charCodeAt(0) - 55; r = (r * (n > 9 ? 100 : 10) + n) % 97; } return r === 1 ? 'IBAN' : null; };
  const RULES = [[/(?<!\d)((?:18|19|20))?(\d{2})(\d{2})(\d{2})([-+ ]?)(\d{3})(\d)(?!\d)/g, person], [/(?<![A-Za-z0-9])[A-Z]{2}\d{2}(?:[ ]?[A-Z0-9]{4}){2,7}(?:[ ]?[A-Z0-9]{1,3})?(?![A-Za-z0-9])/g, m => iban(m[0])],
    [new RegExp(`(?<!${W}.%+\\-])[A-Za-z0-9._%+\\-]{1,64}@[A-Za-z0-9.\\-]{1,253}\\.[A-Za-z]{2,24}(?!${W}])`, 'gu'), () => 'E-POST'], [/(?<![\d+])(?:(?:\+46|0046)[\s-]?\(?0?\)?[\s-]?[1-9]\d{0,2}|0[1-9]\d{0,2})[\s-]?\d{2,3}[\s-]?\d{2}[\s-]?\d{2,3}(?!\d)/g, m => { const n = m[0].replace(/\D/g, '').length; return n >= 8 && n <= 13 ? 'TELEFON' : null; }]];
  const find = s => { const hit = []; for (const [re, kind] of RULES) for (const m of s.matchAll(re)) { const k = kind(m), a = m.index, b = a + m[0].length; if (k && !hit.some(h => a < h.b && h.a < b)) hit.push({ a, b, k }); } return hit.sort((x, y) => x.a - y.a); };
  return { canonical, find };
})();
