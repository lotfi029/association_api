// The false push server of a test stack (stack.sh, association_docs#306): it stands in for Google, Apple, Mozilla and Microsoft. It keeps what
// the API sends and gives the answer that a proof asked for. It can read no message: only the proof, which plays the device, has the keys.
//
//   8080  POST /push/<path>                     as a browser maker's server: 201, or what was set for this path. The API sends here
//                                               (http://push:8080, `Notifications:Push:ExtraOrigin`)
//         GET  /control/received[?path=<path>]  what came, oldest first: { path, headers, body (base64), at }
//         PUT  /control/answer                  { path, status, headers?, delayMs?, times? }: the answer for a path from now on, or
//                                               for the next `times` pushes only
// The stack publishes it on 127.0.0.1 for the proofs (AMS_PUSH_URL; scripts/kproof/proofs/pushlib.mjs).
import http from 'node:http';

const received = [];
const answers = new Map();

async function bodyOf(req) {
  const parts = [];
  for await (const part of req) parts.push(part);
  return Buffer.concat(parts);
}

function answerFor(path) {
  const set = answers.get(path);
  if (!set) return { status: 201 };
  if (set.times !== undefined && (set.times -= 1) <= 0) answers.delete(path);
  return set;
}

http
  .createServer({ keepAliveTimeout: 130_000 }, async (req, res) => {
    const url = new URL(req.url, 'http://push');
    const json = (status, value) => res.writeHead(status, { 'content-type': 'application/json' }).end(JSON.stringify(value));
    try {
      if (req.method === 'GET' && url.pathname === '/control/received') {
        const path = url.searchParams.get('path');
        json(200, received.filter((r) => path === null || r.path === path));
      } else if (req.method === 'PUT' && url.pathname === '/control/answer') {
        const { path, ...answer } = JSON.parse(await bodyOf(req));
        answers.set(path, answer);
        json(200, {});
      } else if (url.pathname.startsWith('/push/')) {
        // Whatever the method: a redirect that was followed would show here as a GET.
        const path = url.pathname.slice('/push/'.length);
        received.push({ path, method: req.method, headers: req.headers, body: (await bodyOf(req)).toString('base64'), at: new Date().toISOString() });
        const { status, headers = {}, delayMs = 0 } = answerFor(path);
        setTimeout(() => res.writeHead(status, headers).end(), delayMs);
      } else {
        json(404, {});
      }
    } catch (e) {
      json(400, { error: e.message });
    }
  })
  .listen(8080, () => console.log('push is up on 8080'));
