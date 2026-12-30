mod index;
mod query;
use index::Index;
use query::Query;
use rayon::prelude::*;
use serde_json::json;
use std::{
    collections::BinaryHeap,
    io::{self, BufRead},
    path::{Path, PathBuf},
    sync::{
        atomic::{AtomicUsize, Ordering::Relaxed},
        mpsc, Arc,
    },
    thread,
    time::{Duration, Instant},
};

fn within(folder: &Path, scope: &Path) -> bool {
    if scope.as_os_str().is_empty() {
        return true;
    }
    let p = folder.as_os_str().as_encoded_bytes();
    let mut s = scope.as_os_str().as_encoded_bytes();
    while s.len() > 3 && s.ends_with(b"\\") {
        s = &s[..s.len() - 1];
    }
    if p.get(..s.len())
        .is_some_and(|start| start.eq_ignore_ascii_case(s))
    {
        return p.len() == s.len() || s.ends_with(b"\\") || p[s.len()] == b'\\';
    }
    if s.is_ascii() {
        return false;
    }
    let mut actual = folder.components();
    scope.components().all(|expected| {
        actual.next().is_some_and(|a| {
            a.as_os_str().eq_ignore_ascii_case(expected.as_os_str())
                || a.as_os_str().to_string_lossy().to_lowercase()
                    == expected.as_os_str().to_string_lossy().to_lowercase()
        })
    })
}

const LIMIT: usize = 100;
type Hit<'a> = (u8, usize, &'a str, &'a Path, bool);
fn keep<'a>(heap: &mut BinaryHeap<Hit<'a>>, hit: Hit<'a>) {
    if heap.len() < LIMIT {
        heap.push(hit)
    } else if hit < *heap.peek().unwrap() {
        *heap.peek_mut().unwrap() = hit
    }
}
#[derive(Default)]
struct Snapshot {
    scope: PathBuf,
    revision: Option<usize>,
    folders: Vec<Arc<index::Folder>>,
    total: usize,
}
impl Snapshot {
    fn search(
        &mut self,
        index: &Index,
        scope: &Path,
        term: &str,
        fuzzy: bool,
        id: usize,
        current: &AtomicUsize,
    ) {
        let start = Instant::now();
        let query = Query::new(term, fuzzy);
        let revision = index.revision.load(Relaxed);
        if self.revision != Some(revision) || self.scope != scope {
            self.scope = scope.to_owned();
            self.revision = Some(revision);
            self.folders = index
                .folders
                .read()
                .unwrap()
                .iter()
                .filter(|(p, _)| within(p, scope))
                .map(|(_, f)| f.clone())
                .collect();
            self.total = self.folders.iter().map(|f| f.entries.len()).sum();
        }
        let total = self.total;
        let hits = self
            .folders
            .par_chunks(256)
            .map(|chunk| {
                let mut heap = BinaryHeap::new();
                if !term.is_empty() {
                    for folder in chunk {
                        for (i, e) in folder.entries.iter().enumerate() {
                            if i % 128 == 0 && current.load(Relaxed) != id {
                                return heap;
                            }
                            if let Some(rank) = query.rank(&e.key, e.dir) {
                                keep(
                                    &mut heap,
                                    (rank, e.name.len(), &e.name, &folder.path, e.dir),
                                );
                            }
                        }
                    }
                }
                heap
            })
            .reduce(BinaryHeap::new, |mut a, b| {
                for h in b {
                    keep(&mut a, h)
                }
                a
            });
        if current.load(Relaxed) != id {
            return;
        }
        let rows: Vec<_> = hits
            .into_sorted_vec()
            .into_iter()
            .map(|(rank, _, name, parent, dir)| json!({"name":name,"parent":parent,"directory":dir,"rank":rank}))
            .collect();
        let response = json!({
            "id":id, "rows":rows, "count":total, "ms":start.elapsed().as_millis(),
            "scanning":index.scanning.load(Relaxed), "unwatched":index.unwatched.load(Relaxed)
        });
        // A closed reader means the UI has exited.
        use std::io::Write;
        let _ = writeln!(io::stdout().lock(), "{response}");
    }
}

fn main() {
    let index = Arc::new(Index::default());
    let mut pending: Vec<PathBuf> = std::env::args_os()
        .skip(1)
        .map(PathBuf::from)
        .filter(|root| root.is_absolute() && root.is_dir())
        .collect();
    pending.sort();
    pending.dedup();
    // Separate reader cancels work immediately when the user types another character.
    let current = Arc::new(AtomicUsize::new(0));
    let generation = current.clone();
    let (tx, rx) = mpsc::sync_channel(64);
    thread::spawn(move || {
        for line in io::stdin().lock().lines().map_while(Result::ok) {
            if let Ok(req) = serde_json::from_str::<(usize, PathBuf, String, bool)>(&line) {
                if req.2.chars().count() > 256 {
                    continue;
                }
                generation.store(req.0, Relaxed);
                if tx.send(req).is_err() {
                    break;
                }
            }
        }
    });
    let mut last = None;
    let mut snapshot = Snapshot::default();
    let mut state = None;
    loop {
        match rx.recv_timeout(Duration::from_millis(450)) {
            Ok(req) => {
                let req = rx.try_iter().last().unwrap_or(req);
                // The hidden panel has no live query. Keep watching without reranking.
                if req.0 == 0 {
                    last = None;
                    continue;
                }
                pending.retain(|root| {
                    if req.1.as_os_str().is_empty() || within(&req.1, root) {
                        index.start(root.clone(), req.1.clone());
                        false
                    } else {
                        true
                    }
                });
                last = Some(req);
                state = None;
            }
            Err(mpsc::RecvTimeoutError::Disconnected) => break,
            Err(_) => {}
        }
        if let Some((id, ref scope, ref term, fuzzy)) = last {
            let now = (index.revision.load(Relaxed), index.scanning.load(Relaxed));
            if state != Some(now) {
                state = Some(now);
                snapshot.search(&index, scope, term.trim(), fuzzy, id, &current);
            }
        }
    }
}

#[test]
fn scopes() {
    assert!(within(Path::new(r"D:\Work\A"), Path::new(r"d:\work")));
    assert!(!within(Path::new(r"D:\Worker"), Path::new(r"D:\Work")));
    assert!(!within(Path::new(r"E:\Work"), Path::new(r"D:\Work")));
    assert!(within(Path::new(r"E:\Work"), Path::new("")));
    assert!(within(Path::new(r"D:\Work"), Path::new(r"D:\work\")));
    assert!(within(Path::new(r"D:\Été\a"), Path::new(r"d:\été")));
    assert!(!within(Path::new(r"D:\été"), Path::new(r"D:\été\a")));
}
