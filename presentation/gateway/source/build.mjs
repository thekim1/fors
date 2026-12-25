// Builds ../fors-gateway.html (the presentation) and ../fors-logo.html (the logo sheet).
// Each is one file that needs no network: node presentation/gateway/source/build.mjs
import fs from 'fs';
const here = import.meta.dirname + '/', rd = f => fs.readFileSync(here + f, 'utf8'), uri = (f, mime) => `data:${mime};base64,` + fs.readFileSync(here + f).toString('base64');
const marks = JSON.parse(rd('logo/marks.json')), fields = JSON.parse(rd('logo/fields.json')), favicon = uri('../logo/fors/fors-favicon.svg', 'image/svg+xml'), geist = uri('assets/geist.woff2', 'font/woff2');
const script = s => s.replaceAll('</script', '<\\/script'), fill = (html, map) => Object.entries(map).reduce((h, [k, v]) => h.replaceAll(k, () => v), html), write = (f, s) => { fs.writeFileSync(here + '../' + f, s); console.log(f, (s.length / 1e6).toFixed(2), 'MB'); };

const img = Object.fromEntries(fs.readdirSync(here + 'assets').filter(f => f.endsWith('.webp')).map(f => [f.slice(0, -5), uri('assets/' + f, 'image/webp')]));
const css = fill(rd('deck/style.css'), { '@asset/geist.woff2': geist, '@asset/geist-mono.woff2': uri('assets/geist-mono.woff2', 'font/woff2') });
const js = `const ASSETS=${JSON.stringify({ fields, img, film: uri('assets/film.mp4', 'video/mp4') })};\n` + ['content', 'pii', 'river', 'mark', 'app'].map(f => rd(`deck/${f}.js`)).join('\n');
write('fors-gateway.html', fill(rd('deck/index.html'), { '@asset/favicon.svg': favicon, '@squircle': marks.squircle, '@fors': marks.fors.d.join(''), '@kalla': marks.kalla.d.join(''), '/*@style*/': css, '/*@script*/': script(js) }));

const river = marks.riverF.map(p => 'M' + p.map(([x, y]) => x.toFixed(2) + ' ' + y.toFixed(2)).join('L') + 'Z').join(''), logo = k => rd(`../logo/${k}/${k}-logo.svg`).trim();
const sheet = `const ASSETS=${JSON.stringify({ fields, img: { 'stones-fors': img['stones-fors'], 'stones-kalla': img['stones-kalla'] }, logo: { fors: logo('fors'), kalla: logo('kalla') } })};\n${rd('deck/mark.js')}\n${rd('sheet/sheet.js')}`;
write('fors-logo.html', fill(rd('sheet/sheet.html'), { '@favicon': favicon, '@geist': geist, '@squircle': marks.squircle, '@riverF': river, '@forsSmall': marks.forsSmall.d.join(''), '@kallaSmall': marks.kallaSmall.d.join(''), '@fors': marks.fors.d.join(''), '@kalla': marks.kalla.d.join(''), '@ui-light': img['overview-light'], '@ui-dark': img['overview-dark'], '@ui-lumen': img['overview-lumen'], '/*@script*/': script(sheet) }));
