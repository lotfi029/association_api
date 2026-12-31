// What the web push runners share (association_docs#306). The proof plays the device: it makes the keys a browser would make, registers with
// them, and reads what the stack's false push server received (../stack/push.mjs) as that device would: RFC 8291, aes128gcm.
import { createDecipheriv, createECDH, hkdfSync, randomBytes, randomUUID } from 'node:crypto';
import { apiLog } from './ntflib.mjs';
import { api, eq, fail, request, sleep, waitFor } from './lib.mjs';

export const DEVICES = '/api/notifications/devices';
/** The false push server as the API knows it. */
export const PUSH_ORIGIN = 'http://push:8080';

async function control(method, path, body) {
  const base = process.env.AMS_PUSH_URL;
  if (!base) throw new Error('AMS_PUSH_URL is not set: web push is proved on a test stack only (scripts/kproof/stack/stack.sh)');
  const res = await fetch(`${base}/control/${path}`, { method, body: body && JSON.stringify(body) });
  if (!res.ok) throw new Error(`the false push server: ${res.status}`);
  return res.json();
}

const secrets = [];
/** What no log may hold of the devices of this run: the paths of their addresses, and their keys. */
export const deviceSecrets = () => [...secrets];

/** A browser on one computer or phone. `renew()` gives it a new address, as a browser does now and then. */
export function newDevice() {
  const keys = createECDH('prime256v1');
  keys.generateKeys();
  const auth = randomBytes(16);
  const device = {
    number: randomUUID(),
    subscription: () => ({ endpoint: device.endpoint, p256dh: keys.getPublicKey('base64url'), auth: auth.toString('base64url') }),
    renew() {
      device.path = randomBytes(16).toString('hex');
      secrets.push(device.path);
      device.endpoint = `${PUSH_ORIGIN}/push/${device.path}`;
    },
    read: (body) => decrypt(body, keys, auth),
  };
  device.renew();
  secrets.push(device.subscription().p256dh, device.subscription().auth);
  return device;
}

/** What the device got: `{ text, payload, headers, method, at }` of each push, oldest first. `text` is the whole message as it was sent, `at` when in ms. */
export async function received(device) {
  return (await control('GET', `received?path=${device.path}`)).map((r) => {
    const text = r.method === 'POST' ? device.read(Buffer.from(r.body, 'base64')) : '';
    return { text, payload: text && JSON.parse(text), headers: r.headers, method: r.method, at: Date.parse(r.at) };
  });
}
/** The titles it showed. */
export const titles = async (device) => (await received(device)).map((r) => r.payload.title);
/** Waits until it has `count` pushes. More that come within a second fail. */
export const gets = async (device, count, what) => (await getEach([[device, count]], what))[0];
/** The same for many devices at once: `[device, count]` of each. */
export async function getEach(devices, what) {
  for (const [device, count] of devices) await waitFor(async () => (await received(device)).length >= count, what, 30000);
  await sleep(1000);
  const got = [];
  for (const [device, count] of devices) {
    got.push(await received(device));
    eq(got.at(-1).length, count, `${what}: how many pushes`);
  }
  return got;
}
/** What the push server answers this device: `{ status, headers?, delayMs?, times? }`. */
export const answers = (device, answer) => control('PUT', 'answer', { path: device.path, ...answer });

/** What sending said in the API's log: `{ level, text }`, oldest first. The levels are `info`, `warn` and `fail` (an error). */
export const pushLog = () => [...apiLog().toString('utf8').matchAll(/^(?:\S+Z)?(\w+): Notifications\.Infrastructure\.Pushing\S*\r?\n +(.*)$/gm)].map(([, level, text]) => ({ level, text }));

/** As a page does when it starts: says which device it is on, and learns whether it is on for this person. */
export const register = (token, device) => api('PUT', `${DEVICES}/${device.number}`, token, device.subscription());
export const turn = (token, device, isOn) => api('PUT', `${DEVICES}/${device.number}/on`, token, { isOn }, [204]);
/** As the sign-out button does. */
export const pause = (token, device) => api('PUT', `${DEVICES}/${device.number}/paused`, token, undefined, [204]);
const areOn = [];
/** For `turnAllOff`: a device that a runner turned on itself. */
export const turnedOn = (person, device) => areOn.push([person, device]);
/** Turns off what `deviceOf`, or the runner itself, turned on. A runner ends with it: the next run on the same stack does not push to the devices of this one. */
export async function turnAllOff() {
  for (const [person, device] of areOn.splice(0)) await request('PUT', `${DEVICES}/${device.number}/on`, { token: person.token, body: { isOn: false } });
}
/** A device that a person turned on, with its trial push behind it. */
export async function deviceOf(person) {
  const device = newDevice();
  await register(person.token, device);
  await turn(person.token, device, true);
  turnedOn(person, device);
  await waitFor(async () => (await received(device)).length === 1, 'the trial push', 30000);
  return device;
}

/** RFC 8291 with RFC 8188: salt (16), record size (4), key id length (1), the sender's public key, then one encrypted record. */
function decrypt(body, keys, auth) {
  const salt = body.subarray(0, 16);
  const sender = body.subarray(21, 21 + body[20]);
  const record = body.subarray(21 + body[20]);
  const derive = (secret, from, info, length) => Buffer.from(hkdfSync('sha256', secret, from, info, length));
  const info = Buffer.concat([Buffer.from('WebPush: info\0'), keys.getPublicKey(), sender]);
  const secret = derive(keys.computeSecret(sender), auth, info, 32);
  const cipher = createDecipheriv('aes-128-gcm', derive(secret, salt, 'Content-Encoding: aes128gcm\0', 16), derive(secret, salt, 'Content-Encoding: nonce\0', 12));
  cipher.setAuthTag(record.subarray(-16));
  const plain = Buffer.concat([cipher.update(record.subarray(0, -16)), cipher.final()]);
  const end = plain.lastIndexOf(2); // the mark of the last record, then only zeros
  if (end < 0) fail('the message has no end mark');
  return plain.subarray(0, end).toString('utf8');
}
