// Sockets of the PC for a simulated network part: TCP both ways and UDP, over Node's net and dgram.
//
// The simulators run a program in one loop that never returns to Node's, and Node's sockets need Node's. So the sockets
// live in a worker thread of their own (this file is that thread's program too), and the two talk by messages, which the
// simulation takes when it wants to (receiveMessageOnPort does not wait for Node's loop). Nothing of run.mjs changes.
//
// Everything is on the PC itself: connections go to 127.0.0.1 and nowhere else, and servers and UDP sockets are on
// 127.0.0.1, unless the caller says { any: true }: then connections go to the address given and servers are on every
// interface (Windows' firewall asks about it).
//
//     const pc = new PcSockets({ any: false });
//     pc.connect(id, address, port)      then { id, kind: 'connected' | 'refused' | 'failed' }
//     pc.listen(id, port)                then { id, kind: 'listening', port } (0: a free one) or 'failed'; for each caller
//                                        { id, kind: 'caller', caller, address, port }, caller its own id from then on
//     pc.write(id, bytes)                then { id, kind: 'written' } once the PC's stack has them
//     pc.end(id), pc.drop(id)            a FIN; a reset
//     pc.more(id)                        the bytes of the last 'data' are taken: send more (one piece is under way at a time)
//     pc.openUdp(id), pc.send(id, address, port, bytes)    then { id, kind: 'bound', port }
//                                        { id, kind: 'data', bytes } (UDP: address and port too), 'ended' (a FIN), 'reset'
//     pc.take(milliseconds)              the next message, waiting so long for one at most; null for none
//     pc.finish()                        what was written goes out; the thread ends

import { createSocket } from 'node:dgram';
import { connect, createServer } from 'node:net';
import { isMainThread, MessageChannel, receiveMessageOnPort, Worker, workerData } from 'node:worker_threads';

const FINISH_LIMIT = 2000; // milliseconds for what is still on its way when the simulation ends

export class PcSockets {
  constructor({ any = false } = {}) {
    const { port1, port2 } = new MessageChannel();
    this.port = port1;
    this.arrived = new Int32Array(new SharedArrayBuffer(4)); // counts the messages: what the simulation waits on
    this.worker = new Worker(new URL(import.meta.url), {
      workerData: { pcSockets: true, any, port: port2, arrived: this.arrived }, transferList: [port2],
    });
    this.worker.unref();
    port1.unref();
  }

  connect(id, address, port) {
    this.port.postMessage({ do: 'connect', id, address, port });
  }

  listen(id, port) {
    this.port.postMessage({ do: 'listen', id, port });
  }

  write(id, bytes) {
    this.port.postMessage({ do: 'write', id, bytes });
  }

  end(id) {
    this.port.postMessage({ do: 'end', id });
  }

  drop(id) {
    this.port.postMessage({ do: 'drop', id });
  }

  more(id) {
    this.port.postMessage({ do: 'more', id });
  }

  openUdp(id) {
    this.port.postMessage({ do: 'openUdp', id });
  }

  send(id, address, port, bytes) {
    this.port.postMessage({ do: 'send', id, address, port, bytes });
  }

  take(milliseconds = 0) {
    const seen = Atomics.load(this.arrived, 0);
    let next = receiveMessageOnPort(this.port);
    if (next === undefined && milliseconds > 0) {
      Atomics.wait(this.arrived, 0, seen, milliseconds);
      next = receiveMessageOnPort(this.port);
    }

    return next?.message ?? null;
  }

  finish() {
    this.port.postMessage({ do: 'finish' });
    for (const end = Date.now() + FINISH_LIMIT; Date.now() < end;) {
      if (this.take(50)?.kind === 'finished') {
        break;
      }
    }
  }
}

// ---- the thread ----------------------------------------------------------------------------------------------------

function run({ any, port, arrived }) {
  const sockets = new Map(); // id -> { tcp }, { server } or { udp }
  let callers = 0;
  const tell = (message) => {
    port.postMessage(message);
    Atomics.add(arrived, 0, 1);
    Atomics.notify(arrived, 0);
  };
  const own = (address) => (any ? address : '127.0.0.1');

  // a connection's events, the same for both ways it is made
  const follow = (id, tcp) => {
    sockets.set(id, { tcp });
    tcp.setNoDelay(true);
    tcp.on('data', (bytes) => {
      tcp.pause();
      tell({ id, kind: 'data', bytes });
    });
    tcp.on('end', () => tell({ id, kind: 'ended' }));
    tcp.on('error', () => {});
    tcp.on('close', (failed) => {
      sockets.delete(id);
      tell({ id, kind: failed ? 'reset' : 'closed' });
    });
  };

  const actions = {
    connect({ id, address, port: to }) {
      const tcp = connect({ host: own(address), port: to, allowHalfOpen: true });
      const failed = (error) => {
        sockets.delete(id);
        tell({ id, kind: error.code === 'ECONNREFUSED' ? 'refused' : 'failed', why: error.code });
      };
      sockets.set(id, { tcp });
      tcp.once('error', failed);
      tcp.once('connect', () => {
        tcp.off('error', failed);
        follow(id, tcp);
        tell({ id, kind: 'connected' });
      });
    },
    listen({ id, port: at }) {
      const server = createServer({ allowHalfOpen: true }, (tcp) => {
        const caller = `caller${++callers}`;
        follow(caller, tcp);
        tell({ id, kind: 'caller', caller, address: tcp.remoteAddress, port: tcp.remotePort });
      });
      server.on('error', (error) => tell({ id, kind: 'failed', why: error.code }));
      server.listen(at, any ? '0.0.0.0' : '127.0.0.1', () => {
        sockets.set(id, { server });
        tell({ id, kind: 'listening', port: server.address().port });
      });
    },
    write({ id, bytes }) {
      sockets.get(id)?.tcp.write(bytes, () => tell({ id, kind: 'written' }));
    },
    end({ id }) {
      sockets.get(id)?.tcp.end();
    },
    drop({ id }) {
      const { tcp, server, udp } = sockets.get(id) ?? {};
      sockets.delete(id);
      tcp?.destroy();
      server?.close();
      udp?.close();
    },
    more({ id }) {
      sockets.get(id)?.tcp.resume();
    },
    openUdp({ id }) {
      const udp = createSocket('udp4');
      sockets.set(id, { udp });
      udp.on('message', (bytes, from) => tell({ id, kind: 'data', bytes, address: from.address, port: from.port }));
      udp.on('error', () => {}); // a port that nobody has: UDP says nothing
      udp.bind(0, any ? '0.0.0.0' : '127.0.0.1', () => tell({ id, kind: 'bound', port: udp.address().port }));
    },
    send({ id, address, port: to, bytes }) {
      sockets.get(id)?.udp.send(bytes, to, own(address));
    },
    finish() {
      // what was written goes out before the thread ends
      const open = [...sockets.values()].filter(({ tcp }) => tcp !== undefined && !tcp.destroyed);
      let left = open.length;
      const done = () => {
        if (left-- <= 0) {
          tell({ kind: 'finished' });
          setTimeout(() => process.exit(0), 50);
        }
      };
      open.forEach(({ tcp }) => tcp.writableEnded ? (tcp.writableFinished ? done() : tcp.once('finish', done)) : tcp.end(done));
      done();
    },
  };
  port.on('message', (message) => actions[message.do](message));
}

if (!isMainThread && workerData?.pcSockets) {
  run(workerData);
}
