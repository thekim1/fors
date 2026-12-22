// The UI kit in an application that copies it from Fors (docs/admin-ui.md, "The UI kit"). Run it in that application's
// admin UI folder:
//
//   node scripts/ui-kit-sync.mjs update <fors checkout> [--adopt]   copies the kit's files and writes ui-kit.lock.json
//   node scripts/ui-kit-sync.mjs check                              fails when a copied file was edited here (for CI)
//
// A file that must differ here is named under "adapted" in the lock, with the reason: it is never overwritten, and an
// update says when Fors has changed it. --adopt is for the first update, which replaces files that are already here.
import { createHash } from 'node:crypto'
import { copyFileSync, existsSync, mkdirSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import process from 'node:process'

const LOCK = 'ui-kit.lock.json'
const KIT = 'ui-kit.json'
const SOURCE = 'src/admin-ui'

const readJson = (path) => JSON.parse(readFileSync(path, 'utf8'))
// Line endings don't count: a Windows checkout may have CRLF.
const hash = (path) => createHash('sha256').update(readFileSync(path, 'latin1').replaceAll('\r\n', '\n'), 'latin1').digest('hex')

function fail(message, files = []) {
  console.error([message, ...files.map((f) => `  ${f}`)].join('\n'))
  process.exit(1)
}

/** The kit's files, `folder/*` written out, and the kit's own list. */
function kitFiles(source) {
  const listed = readJson(join(source, KIT)).files.flatMap((entry) => {
    if (!entry.endsWith('/*')) return [entry]
    const folder = entry.slice(0, -2)
    return readdirSync(join(source, folder)).filter((name) => statSync(join(source, folder, name)).isFile()).map((name) => `${folder}/${name}`)
  })
  return [...new Set([KIT, ...listed])].sort()
}

/** The copies that are not as they were copied. */
const edited = (lock) => Object.entries(lock.files).filter(([path, sha]) => !(path in lock.adapted) && (!existsSync(path) || hash(path) !== sha)).map(([path]) => path)

function update(checkout, adopt) {
  const source = join(checkout, SOURCE)
  if (!existsSync(join(source, KIT))) fail(`There is no ${SOURCE}/${KIT} in ${checkout}.`)
  const known = existsSync(LOCK)
  const lock = { adapted: {}, files: {}, ...(known ? readJson(LOCK) : {}) }
  const files = kitFiles(source)

  // Everything that would be lost is found before anything is written.
  const mine = known ? edited(lock).filter((path) => existsSync(path)) : []
  if (mine.length) fail(`Nothing was changed: these copies were edited here. Take the change to Fors, or name the file under "adapted" in ${LOCK}.`, mine)
  const present = files.filter((path) => !(path in lock.adapted) && !(path in lock.files) && existsSync(path) && hash(path) !== hash(join(source, path)))
  if (present.length && !adopt) fail('Nothing was changed: these files are here already and differ. Run again with --adopt to replace them.', present)

  const review = []
  const shas = {}
  for (const path of files) {
    shas[path] = hash(join(source, path))
    if (path in lock.adapted) {
      if (lock.files[path] !== shas[path]) review.push(path)
      continue
    }
    if (existsSync(path) && hash(path) === shas[path]) continue
    mkdirSync(dirname(path), { recursive: true })
    copyFileSync(join(source, path), path)
    console.log(`${path in lock.files ? 'updated' : 'added  '} ${path}`)
  }
  for (const path of Object.keys(lock.files)) {
    if (path in shas || path in lock.adapted) continue
    rmSync(path, { force: true })
    console.log(`removed ${path}`)
  }

  const version = readJson(join(source, KIT)).version
  writeFileSync(LOCK, `${JSON.stringify({ source: 'github.com/thekim1/fors', version, adapted: lock.adapted, files: shas }, null, 2)}\n`)
  if (review.length) console.log(['Fors changed these files, which are adapted here. Bring the change over by hand:', ...review.map((f) => `  ${f}`)].join('\n'))
  console.log(`UI kit ${version}: ${files.length} files.`)
}

function check() {
  if (!existsSync(LOCK)) fail(`There is no ${LOCK} here: run "update <fors checkout>" first.`)
  const lock = readJson(LOCK)
  const wrong = edited(lock)
  if (wrong.length) fail(`These files are copies of the UI kit and were edited or removed here. Make the change in Fors, or name the file under "adapted" in ${LOCK}.`, wrong)
  console.log(`UI kit ${lock.version}: ${Object.keys(lock.files).length} files, as copied.`)
}

const [command, ...rest] = process.argv.slice(2)
const checkout = rest.find((a) => !a.startsWith('--'))
if (command === 'check') check()
else if (command === 'update' && checkout) update(checkout, rest.includes('--adopt'))
else fail('Usage: node scripts/ui-kit-sync.mjs update <fors checkout> [--adopt] | check')
