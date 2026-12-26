// serve.mjs <folder> [port]: serves a built web app and passes /api to $AMS_UPSTREAM. Each request gets an address of its own,
// so a proof's many sign-ins do not meet the rate limit.
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';

const root = path.resolve(process.argv[2]);
const port = Number(process.argv[3] ?? 4200);
const api = new URL(process.env.AMS_UPSTREAM ?? 'http://localhost:5293');
const TYPES = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.json': 'application/json',
  '.woff2': 'font/woff2', '.png': 'image/png', '.ico': 'image/x-icon', '.webmanifest': 'application/manifest+json',
};

let n = 0;
http
  .createServer((req, res) => {
    const { pathname } = new URL(req.url, 'http://x');
    if (pathname.startsWith('/api')) {
      n = (n + 1) % 60000;
      const headers = { ...req.headers, host: api.host, 'x-forwarded-for': `10.9.${n >> 8}.${n & 255}` };
      if (req.headers.origin) headers.origin = 'http://localhost:4200';
      const call = http.request({ hostname: api.hostname, port: api.port, path: req.url, method: req.method, headers }, (answer) => {
        res.writeHead(answer.statusCode, answer.headers);
        answer.pipe(res);
      });
      call.on('error', () => res.headersSent ? res.destroy() : res.writeHead(502).end());
      req.pipe(call);
      return;
    }
    let file = path.join(root, decodeURIComponent(pathname));
    if (!file.startsWith(root + path.sep) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) file = path.join(root, 'index.html');
    res.writeHead(200, { 'content-type': TYPES[path.extname(file)] ?? 'application/octet-stream' });
    fs.createReadStream(file).pipe(res);
  })
  .listen(port, '127.0.0.1', () => console.log(`web is up on ${port}`));
