use notify::{event::ModifyKind, EventKind, RecursiveMode, Watcher};
use std::{
    collections::{HashMap, HashSet},
    fs,
    os::windows::fs::MetadataExt,
    path::{Path, PathBuf},
    sync::{
        atomic::{AtomicUsize, Ordering::Relaxed},
        mpsc, Arc, RwLock,
    },
    thread,
    time::Duration,
};

pub struct Entry {
    pub name: Box<str>,
    pub key: Box<str>,
    pub dir: bool,
}
pub struct Folder {
    pub path: PathBuf,
    pub entries: Vec<Entry>,
}
#[derive(Default)]
pub struct Index {
    pub folders: RwLock<HashMap<PathBuf, Arc<Folder>>>,
    pub scanning: AtomicUsize,
    pub revision: AtomicUsize,
    pub unwatched: AtomicUsize,
}

const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x400;

fn readable_dir(path: &Path) -> bool {
    fs::symlink_metadata(path)
        .is_ok_and(|m| m.is_dir() && m.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT == 0)
}

impl Index {
    fn refresh(&self, path: &Path) -> Vec<PathBuf> {
        let mut children = Vec::new();
        let mut entries = Vec::new();
        if readable_dir(path) {
            if let Ok(list) = fs::read_dir(path) {
                for entry in list.flatten() {
                    let Ok(meta) = entry.metadata() else { continue };
                    if meta.is_dir() && meta.file_attributes() & FILE_ATTRIBUTE_REPARSE_POINT == 0 {
                        children.push(entry.path())
                    }
                    let Ok(name) = entry.file_name().into_string() else {
                        continue;
                    };
                    entries.push(Entry {
                        key: name.to_lowercase().into(),
                        name: name.into(),
                        dir: meta.is_dir(),
                    });
                }
            }
        }
        let folder = Arc::new(Folder {
            path: path.to_owned(),
            entries,
        });
        self.folders
            .write()
            .unwrap()
            .insert(path.to_owned(), folder);
        self.revision.fetch_add(1, Relaxed);
        children
    }
    pub fn scan(&self, root: PathBuf) {
        let mut stack = vec![root];
        while let Some(path) = stack.pop() {
            stack.extend(self.refresh(&path))
        }
    }
    fn update(&self, paths: HashSet<PathBuf>) {
        let mut parents = HashSet::new();
        for p in paths {
            if let Some(parent) = p.parent() {
                parents.insert(parent.to_owned());
            }
            if readable_dir(&p) {
                self.scan(p);
            } else if self.folders.read().unwrap().contains_key(&p) {
                self.folders
                    .write()
                    .unwrap()
                    .retain(|k, _| !k.starts_with(&p));
                self.revision.fetch_add(1, Relaxed);
            }
        }
        for p in parents {
            if readable_dir(&p) {
                self.refresh(&p);
            }
        }
    }
    pub fn start(self: &Arc<Self>, root: PathBuf, priority: PathBuf) {
        let index = self.clone();
        self.scanning.fetch_add(1, Relaxed);
        thread::spawn(move || {
            let (tx, rx) = mpsc::sync_channel(8192);
            let overflow = Arc::new(std::sync::atomic::AtomicBool::new(false));
            let flag = overflow.clone();
            let watcher = notify::recommended_watcher(move |e: notify::Result<notify::Event>| {
                // Content writes are irrelevant to a name index. Drop before queuing.
                if let Ok(event) = &e {
                    if !event.need_rescan()
                        && matches!(
                            event.kind,
                            EventKind::Modify(ModifyKind::Any | ModifyKind::Data(_))
                        )
                    {
                        return;
                    }
                }
                if tx.try_send(e).is_err() {
                    flag.store(true, Relaxed)
                }
            })
            .and_then(|mut w| {
                w.watch(&root, RecursiveMode::Recursive)?;
                Ok(w)
            });
            if watcher.is_err() {
                index.unwatched.fetch_add(1, Relaxed);
            }
            loop {
                let mut stack = vec![root.clone()];
                while let Some(dir) = stack.pop() {
                    let mut children = index.refresh(&dir);
                    // Visit the active folder first, following only real directories.
                    if let Some(i) = children.iter().position(|p| priority.starts_with(p)) {
                        let next = children.swap_remove(i);
                        children.push(next);
                    }
                    stack.extend(children);
                }
                index.scanning.fetch_sub(1, Relaxed);
                if watcher.is_err() {
                    thread::sleep(Duration::from_secs(300))
                } else {
                    while let Ok(event) = rx.recv() {
                        thread::sleep(Duration::from_millis(120));
                        let mut paths = HashSet::new();
                        let mut rebuild = overflow.swap(false, Relaxed);
                        for e in std::iter::once(event).chain(rx.try_iter().take(8192)) {
                            match e {
                                Ok(e)
                                    if !e.need_rescan()
                                        && !e.paths.is_empty()
                                        && !matches!(e.kind, notify::EventKind::Any) =>
                                {
                                    paths.extend(
                                        e.paths
                                            .into_iter()
                                            .filter(|p| p != &root && p.starts_with(&root)),
                                    )
                                }
                                _ => rebuild = true,
                            }
                        }
                        if rebuild {
                            break;
                        }
                        index.update(paths);
                    }
                }
                index.scanning.fetch_add(1, Relaxed);
                index
                    .folders
                    .write()
                    .unwrap()
                    .retain(|k, _| !k.starts_with(&root));
                index.revision.fetch_add(1, Relaxed);
            }
        });
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn rename_tree() {
        let root = std::env::temp_dir().join(format!("fast-index-test-{}", std::process::id()));
        fs::create_dir(&root).unwrap();
        let old = root.join("old");
        let new = root.join("new");
        fs::create_dir(&old).unwrap();
        fs::write(old.join("Résumé.txt"), "").unwrap();
        let i = Index::default();
        i.scan(root.clone());
        fs::rename(&old, &new).unwrap();
        i.update(HashSet::from([old.clone(), new.clone()]));
        let folders = i.folders.read().unwrap();
        assert!(!folders.contains_key(&old));
        assert_eq!(&*folders[&new].entries[0].key, "résumé.txt");
        fs::remove_file(new.join("Résumé.txt")).unwrap();
        fs::remove_dir(new).unwrap();
        fs::remove_dir(root).unwrap();
    }
}
