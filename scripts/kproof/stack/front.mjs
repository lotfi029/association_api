// The door of a test stack's API (stack.sh, association_docs#117). It gives each request a client address of its own, so a
// proof's many sign-ins do not meet the limits of 10 sign-ins and 60 refreshes a minute for one address. The limits stay as they
// are in the API: it believes this address only because the stack lists its own subnet in ForwardedHeaders:KnownNetworks.
//
//   8080  from the web's Caddy (which knows this container as `api`): always an address of its own
//   8081  published on 127.0.0.1 for the API proofs: the same, but a proof that sends its own X-Forwarded-For keeps it (sec3)
//
// Everything else passes through unchanged: the Host header too, because the API compares it with the browser's Origin.
import http from 'node:http';

const upstream = new URL(process.env.UPSTREAM ?? 'http://backend:8080');

let n = 0;
/** 10.9.0.1, 10.9.0.2, …: outside every stack's subnet, and round again after 60000 requests. */
function nextAddress() {
  n = (n % 60000) + 1;
  return `10.9.${n >> 8}.${n & 255}`;
}

function serve(port, keepsGiven) {
  // As long as the API's own (Kestrel, 130 s): a proof that works for more than Node's 5 s between two requests finds it open.
  http
    .createServer({ keepAliveTimeout: 130_000 }, (req, res) => {
      const headers = { ...req.headers };
      delete headers.connection;
      headers['x-forwarded-for'] = (keepsGiven && req.headers['x-forwarded-for']) || nextAddress();
      const call = http.request(
        { hostname: upstream.hostname, port: upstream.port, path: req.url, method: req.method, headers, agent: false },
        (answer) => {
          const back = { ...answer.headers };
          delete back.connection;
          res.writeHead(answer.statusCode, back);
          answer.on('error', () => res.destroy());
          answer.pipe(res);
        },
      );
      call.on('error', (e) => {
        if (res.headersSent || res.destroyed) res.destroy();
        else res.writeHead(502, { 'content-type': 'text/plain' }).end(`front: ${e.code ?? 'error'}`);
      });
      // The caller went away before the answer was complete: the API is told so too.
      res.on('close', () => { if (!res.writableFinished) call.destroy(); });
      req.pipe(call);
    })
    .listen(port, () => console.log(`front is up on ${port}`));
}

serve(8080, false);
serve(8081, true);
