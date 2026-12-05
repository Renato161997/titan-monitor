//! HTTP server for the interface: static files built into the binary, server-sent events and
//! Prometheus metrics. Read-only: it accepts GET only and never changes anything.
//! On a loopback address no code is asked; on any other address every request needs the access
//! code (once in the query string, then a cookie; or a bearer token for /metrics).

use std::io::{BufRead, BufReader, Write};
use std::net::{SocketAddr, TcpListener, TcpStream};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::mpsc::{sync_channel, RecvTimeoutError, SyncSender};
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::Duration;

macro_rules! ui {
    ($name:literal) => {
        include_bytes!(concat!("../../src/TitanMon/ui/", $name))
    };
}

const FILES: &[(&str, &str, &[u8])] = &[
    ("index.html", "text/html; charset=utf-8", ui!("index.html")),
    ("app.js", "text/javascript; charset=utf-8", ui!("app.js")),
    ("i18n.js", "text/javascript; charset=utf-8", ui!("i18n.js")),
    ("app.css", "text/css; charset=utf-8", ui!("app.css")),
    ("logo.svg", "image/svg+xml", ui!("logo.svg")),
    ("kiosk.html", "text/html; charset=utf-8", ui!("kiosk.html")),
    (
        "kiosk.js",
        "text/javascript; charset=utf-8",
        ui!("kiosk.js"),
    ),
    (
        "uPlot.iife.min.js",
        "text/javascript; charset=utf-8",
        ui!("uPlot.iife.min.js"),
    ),
    (
        "uPlot.min.css",
        "text/css; charset=utf-8",
        ui!("uPlot.min.css"),
    ),
];

const MAX_CONNECTIONS: usize = 32;
const MAX_STREAMS: usize = 8;

pub trait Source: Send + Sync + 'static {
    /// Messages a new browser needs: settings, history, last reading.
    fn initial(&self) -> Vec<String>;
    fn metrics(&self) -> String;
}

#[derive(Clone)]
pub struct Broadcaster {
    clients: Arc<Mutex<Vec<SyncSender<Arc<String>>>>>,
}

impl Broadcaster {
    pub fn new() -> Self {
        Broadcaster {
            clients: Arc::new(Mutex::new(Vec::new())),
        }
    }
    pub fn count(&self) -> usize {
        self.clients.lock().unwrap().len()
    }
    pub fn send(&self, json: String) {
        let line = Arc::new(format!("data: {json}\n\n"));
        // A full queue means a stuck client: drop the message for it, never block the sampler.
        self.clients.lock().unwrap().retain(|c| {
            !matches!(
                c.try_send(line.clone()),
                Err(std::sync::mpsc::TrySendError::Disconnected(_))
            )
        });
    }
}

pub fn serve<S: Source>(
    addr: SocketAddr,
    code: Option<String>,
    source: Arc<S>,
    events: Broadcaster,
) -> std::io::Result<()> {
    let listener = TcpListener::bind(addr)?;
    let open = Arc::new(AtomicUsize::new(0));
    let code = Arc::new(code);
    thread::spawn(move || {
        for stream in listener.incoming().flatten() {
            if open.load(Ordering::SeqCst) >= MAX_CONNECTIONS {
                continue; // dropped: closes the socket
            }
            open.fetch_add(1, Ordering::SeqCst);
            let (open, code, source, events) =
                (open.clone(), code.clone(), source.clone(), events.clone());
            thread::spawn(move || {
                let _ = handle(stream, code.as_deref(), &*source, &events);
                open.fetch_sub(1, Ordering::SeqCst);
            });
        }
    });
    Ok(())
}

struct Request {
    method: String,
    path: String,
    query_code: Option<String>,
    cookie_code: Option<String>,
    bearer: Option<String>,
}

fn parse(stream: &TcpStream) -> std::io::Result<Request> {
    stream.set_read_timeout(Some(Duration::from_secs(10)))?;
    let mut reader = BufReader::new(stream.try_clone()?);
    let mut line = String::new();
    reader.read_line(&mut line)?;
    let mut parts = line.split_whitespace();
    let method = parts.next().unwrap_or("").to_string();
    let target = parts.next().unwrap_or("/").to_string();
    let (path, query) = target
        .split_once('?')
        .map(|(p, q)| (p.to_string(), q.to_string()))
        .unwrap_or((target.clone(), String::new()));
    let query_code = query
        .split('&')
        .find_map(|kv| kv.strip_prefix("code="))
        .map(|s| s.to_string());
    let (mut cookie_code, mut bearer) = (None, None);
    let mut total = 0;
    loop {
        let mut h = String::new();
        let n = reader.read_line(&mut h)?;
        total += n;
        if n == 0 || h == "\r\n" || h == "\n" || total > 16 * 1024 {
            break;
        }
        let (name, value) = h.split_once(':').unwrap_or(("", ""));
        let value = value.trim();
        match name.to_ascii_lowercase().as_str() {
            "cookie" => {
                cookie_code = value
                    .split(';')
                    .find_map(|c| c.trim().strip_prefix("tm="))
                    .map(|s| s.to_string())
            }
            "authorization" => bearer = value.strip_prefix("Bearer ").map(|s| s.trim().to_string()),
            _ => {}
        }
    }
    Ok(Request {
        method,
        path,
        query_code,
        cookie_code,
        bearer,
    })
}

fn same(a: Option<&str>, code: &str) -> bool {
    let Some(a) = a else { return false };
    if a.len() != code.len() {
        return false;
    }
    a.bytes()
        .zip(code.bytes())
        .fold(0u8, |acc, (x, y)| acc | (x ^ y))
        == 0
}

const SECURITY_HEADERS: &str = "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nCache-Control: no-store\r\n";

fn respond(
    stream: &mut TcpStream,
    status: &str,
    ctype: &str,
    extra: &str,
    body: &[u8],
) -> std::io::Result<()> {
    write!(stream, "HTTP/1.1 {status}\r\nContent-Type: {ctype}\r\nContent-Length: {}\r\n{SECURITY_HEADERS}{extra}Connection: close\r\n\r\n", body.len())?;
    stream.write_all(body)
}

fn handle<S: Source>(
    mut stream: TcpStream,
    code: Option<&str>,
    source: &S,
    events: &Broadcaster,
) -> std::io::Result<()> {
    let req = parse(&stream)?;
    if req.method != "GET" {
        return respond(&mut stream, "405 Method Not Allowed", "text/plain", "", b"");
    }
    // Liveness for the updater and watchdogs: no data, so no code needed.
    if req.path == "/healthz" {
        return respond(&mut stream, "200 OK", "text/plain", "", b"ok");
    }
    if let Some(code) = code {
        let by_query = same(req.query_code.as_deref(), code);
        if !(by_query
            || same(req.cookie_code.as_deref(), code)
            || same(req.bearer.as_deref(), code))
        {
            thread::sleep(Duration::from_millis(500));
            return respond(
                &mut stream,
                "401 Unauthorized",
                "text/plain; charset=utf-8",
                "",
                b"Titan Monitor: add ?code=<access code> to the address.",
            );
        }
        if by_query {
            let to = if req.path == "/" {
                "/index.html"
            } else {
                req.path.as_str()
            };
            let extra = format!("Location: {to}\r\nSet-Cookie: tm={code}; Path=/; HttpOnly; SameSite=Strict; Max-Age=31536000\r\n");
            return respond(&mut stream, "302 Found", "text/plain", &extra, b"");
        }
    }

    match req.path.as_str() {
        "/api/events" => stream_events(stream, source, events),
        "/favicon.ico" => respond(&mut stream, "204 No Content", "text/plain", "", b""),
        "/metrics" => respond(
            &mut stream,
            "200 OK",
            "text/plain; version=0.0.4; charset=utf-8",
            "",
            source.metrics().as_bytes(),
        ),
        path => {
            let name = if path == "/" {
                "index.html"
            } else {
                path.trim_start_matches('/')
            };
            match FILES.iter().find(|(n, _, _)| *n == name) {
                Some((_, ctype, body)) => {
                    let csp = if name.ends_with(".html") {
                        "Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'\r\n"
                    } else {
                        ""
                    };
                    respond(&mut stream, "200 OK", ctype, csp, body)
                }
                None => respond(&mut stream, "404 Not Found", "text/plain", "", b""),
            }
        }
    }
}

fn stream_events<S: Source>(
    mut stream: TcpStream,
    source: &S,
    events: &Broadcaster,
) -> std::io::Result<()> {
    if events.count() >= MAX_STREAMS {
        return respond(
            &mut stream,
            "503 Service Unavailable",
            "text/plain",
            "",
            b"",
        );
    }
    let (tx, rx) = sync_channel::<Arc<String>>(200);
    write!(stream, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\n{SECURITY_HEADERS}Connection: keep-alive\r\n\r\n")?;
    for m in source.initial() {
        write!(stream, "data: {m}\n\n")?;
    }
    stream.flush()?;
    events.clients.lock().unwrap().push(tx);
    loop {
        match rx.recv_timeout(Duration::from_secs(15)) {
            Ok(line) => stream.write_all(line.as_bytes())?,
            Err(RecvTimeoutError::Timeout) => stream.write_all(b": keep-alive\n\n")?,
            Err(RecvTimeoutError::Disconnected) => return Ok(()),
        }
        stream.flush()?;
    }
}

/// Ten characters from an alphabet without look-alikes, from the kernel's random source.
pub fn new_code() -> String {
    const ALPHABET: &[u8] = b"abcdefghjkmnpqrstuvwxyz23456789";
    let mut bytes = [0u8; 10];
    let mut f = std::fs::File::open("/dev/urandom").expect("/dev/urandom");
    std::io::Read::read_exact(&mut f, &mut bytes).expect("random bytes");
    bytes
        .iter()
        .map(|b| ALPHABET[*b as usize % ALPHABET.len()] as char)
        .collect()
}
