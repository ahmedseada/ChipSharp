// The PC's side of the simulated ESP-AT modem (espat.mjs): real sockets, TCP and UDP, in a thread of their own, as the
// simulators' main loops never return to Node's while a program runs. The model posts what the program asked for and
// takes what came of it, both on a message port; a counter the two threads share wakes the model when there is something.
//
// It connects to 127.0.0.1 alone, and sends datagrams there alone, unless the model was given the option "any" by the
// person who runs it. A server listens on 127.0.0.1 whatever the options; a UDP socket is on 127.0.0.1 too, but with "any",
// when its peer is another address: then it is on every interface, as answers could not come otherwise.
//
// What the model posts (each connection by a number of the model's own, never used twice):
//
//     { do: 'connect', conn, address, port }      answered: { connected: conn } or { failed: conn, why }
//     { do: 'udp', conn, port, open }             a UDP socket on 127.0.0.1:port (from 49152 on any free one when that
//                                                 is taken; open: on every interface, so that it reaches others);
//                                                 answered as 'connect', with the port: { connected: conn, port }
//     { do: 'send', conn, data, address, port }   answered: { sent: conn, ok }
//     { do: 'more', conn }                        the model has room again: a TCP connection reads on
//     { do: 'close', conn }
//     { do: 'listen', port }                      answered: { listening: port, ok, why }
//     { do: 'unlisten' }
//     { do: 'resolve', name }                     asked only with "any"; answered: { resolved: name, address or null }
//
// and what comes by itself: { data, conn, address, port }, { ended: conn }, { client: conn, address, port }.

import { createSocket } from 'node:dgram';
import { lookup } from 'node:dns';
import { createServer, Socket } from 'node:net';
import { workerData } from 'node:worker_threads';

const HERE = '127.0.0.1';
const { port: model, signal, any } = workerData;
const connections = new Map();
let server = null;
let clients = 0;

function post(message) {
  model.postMessage(message);
  Atomics.add(signal, 0, 1);
  Atomics.notify(signal, 0);
}

const allowed = (address) => any || address === HERE;

// A TCP connection's events: each piece of data stops the reading until the model asks for more.
function attach(conn, socket) {
  connections.set(conn, socket);
  socket.setNoDelay(true);
  socket.on('data', (data) => {
    socket.pause();
    post({ data, conn });
  });
  socket.on('error', () => {}); // 'close' follows
  socket.on('close', () => {
    if (connections.delete(conn)) {
      post({ ended: conn });
    }
  });
}

const actions = {
  connect({ conn, address, port }) {
    if (!allowed(address)) {
      post({ failed: conn, why: 'only 127.0.0.1 without the option any' });
      return;
    }

    const socket = new Socket();
    const failed = (error) => post({ failed: conn, why: error.code ?? error.message });
    socket.once('error', failed);
    socket.connect(port, address, () => {
      socket.off('error', failed);
      attach(conn, socket);
      post({ connected: conn });
    });
  },
  udp({ conn, port, open }) {
    const socket = createSocket('udp4');
    socket.once('error', (error) => {
      socket.close();
      if (port >= 49152) {
        actions.udp({ conn, port: 0, open }); // a program that asked for any port may have got one of the PC's
      } else {
        post({ failed: conn, why: error.code ?? error.message });
      }
    });
    socket.bind(port, any && open ? undefined : HERE, () => {
      socket.removeAllListeners('error');
      socket.on('error', () => {}); // a datagram to a closed port, say: UDP has no more to tell
      connections.set(conn, socket);
      socket.on('message', (data, { address, port: from }) => post({ data, conn, address, port: from }));
      post({ connected: conn, port: socket.address().port });
    });
  },
  send({ conn, data, address, port }) {
    const socket = connections.get(conn);
    if (socket === undefined || (address !== undefined && !allowed(address))) {
      post({ sent: conn, ok: false });
    } else if (address !== undefined) {
      socket.send(data, port, address, (error) => post({ sent: conn, ok: !error }));
    } else {
      socket.write(data, (error) => post({ sent: conn, ok: !error }));
    }
  },
  more({ conn }) {
    connections.get(conn)?.resume();
  },
  close({ conn }) {
    const socket = connections.get(conn);
    connections.delete(conn);
    if (socket instanceof Socket) {
      socket.end(); // what was written still goes out
      socket.resume();
    } else {
      socket?.close();
    }
  },
  listen({ port }) {
    server = createServer((socket) => {
      const conn = -++clients; // the model's own numbers are above 0
      const { remoteAddress, remotePort } = socket;
      attach(conn, socket);
      post({ client: conn, address: remoteAddress, port: remotePort });
    });
    server.once('error', (error) => post({ listening: port, ok: false, why: error.code }));
    server.listen(port, HERE, () => post({ listening: port, ok: true }));
  },
  unlisten() {
    server?.close();
    server = null;
  },
  resolve({ name }) {
    lookup(name, { family: 4 }, (error, address) => post({ resolved: name, address: error ? null : address }));
  },
};

model.on('message', (message) => actions[message.do](message));
