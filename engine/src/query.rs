use memchr::memmem::Finder;
use rocketgrep::{ApproxAlgorithm, MatcherConfig, PatternMatcher};

pub struct Query {
    words: Vec<(String, bool)>,
    extension: Option<String>,
    fuzzy: Option<(PatternMatcher, Finder<'static>, Finder<'static>)>,
}

fn literal(pattern: &str, edits: u32) -> PatternMatcher {
    PatternMatcher::new(MatcherConfig {
        pattern: pattern.into(),
        fixed_strings: true,
        ignore_case: false,
        smart_case: false,
        edit_distance: edits,
        approx_algorithm: ApproxAlgorithm::Auto,
    })
    .unwrap()
}

impl Query {
    pub fn new(input: &str, fuzzy: bool) -> Self {
        let mut extension = None;
        let mut words = Vec::new();
        for term in input.to_lowercase().split_whitespace() {
            if let Some(ext) = term.strip_prefix("ext:") {
                extension = Some(ext.trim_start_matches('.').to_string())
            } else {
                words.push(term.to_owned())
            }
        }
        // One byte edit leaves at least one half intact. Never filter by the full typo.
        let fuzzy = if fuzzy
            && words.len() == 1
            && words[0].is_ascii()
            && (4..=64).contains(&words[0].len())
            && !words[0].contains(['*', '?'])
        {
            let term = &words[0];
            let (a, b) = term.split_at(term.len() / 2);
            Some((
                literal(term, 1),
                Finder::new(a).into_owned(),
                Finder::new(b).into_owned(),
            ))
        } else {
            None
        };
        Self {
            words: words
                .into_iter()
                .map(|w| {
                    let wildcard = w.contains(['*', '?']);
                    (w, wildcard)
                })
                .collect(),
            extension,
            fuzzy,
        }
    }
    pub fn rank(&self, name: &str, dir: bool) -> Option<u8> {
        if let Some(ext) = &self.extension {
            if dir || name.rsplit_once('.').map(|p| p.1) != Some(ext.as_str()) {
                return None;
            }
        }
        for (word, wildcard) in &self.words {
            if *wildcard {
                if !glob(word, name) {
                    return None;
                }
            } else if !name.contains(word) {
                let (matcher, a, b) = self.fuzzy.as_ref()?;
                let bytes = name.as_bytes();
                if !name.is_ascii() || (a.find(bytes).is_none() && b.find(bytes).is_none()) {
                    return None;
                }
                return (!matcher.find_iter(bytes).is_empty()).then_some(3);
            }
        }
        Some(match self.words.first() {
            Some((_, true)) => 4,
            Some((w, _)) if w == name => 0,
            Some((w, _)) if name.starts_with(w) => 1,
            _ => 2,
        })
    }
}

fn glob(mut p: &str, mut s: &str) -> bool {
    let mut star = None;
    while !s.is_empty() {
        let c = s.chars().next().unwrap();
        match p.chars().next() {
            Some('*') => {
                p = &p[1..];
                star = Some((p, s));
            }
            Some(x) if x == '?' || x == c => {
                p = &p[x.len_utf8()..];
                s = &s[c.len_utf8()..];
            }
            _ => match star {
                Some((tail, old)) if !old.is_empty() => {
                    p = tail;
                    s = &old[old.chars().next().unwrap().len_utf8()..];
                    star = Some((p, s));
                }
                _ => return false,
            },
        }
    }
    p.trim_matches('*').is_empty()
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn matches() {
        assert_eq!(Query::new("resme", true).rank("resume.pdf", false), Some(3));
        assert_eq!(Query::new("resme", false).rank("resume.pdf", false), None);
        assert_eq!(
            Query::new("annual ext:PDF", false).rank("annual plan.pdf", false),
            Some(1)
        );
        assert_eq!(Query::new("ext:pdf", false).rank("annual.pdf", true), None);
        assert!(glob("*?e.*", "résuméfile.txt"));
        assert!(!glob("*.txt", "book.txt.zip"));
        assert_eq!(Query::new("ÉTÉ", false).rank("été", false), Some(0));
    }

    #[test]
    fn unicode_and_boundaries() {
        assert!(glob("?*.txt", "🐦.txt"));
        assert!(!glob("??.txt", "🐦.txt"));
        assert_eq!(Query::new("a", true).rank("b.txt", false), None);
        assert_eq!(
            Query::new("report ext:txt", false).rank("report.txt.bak", false),
            None
        );
        assert_eq!(
            Query::new("report 2026", false).rank("2026 report.txt", false),
            Some(2)
        );
    }

    #[test]
    #[ignore]
    fn million() {
        let names: Vec<_> = (0..1_000_000)
            .map(|i| format!("project_{i:06}_notes.txt"))
            .collect();
        for term in ["539872", "projezt", "539x72"] {
            let exact = literal(term, 0);
            let fuzzy = literal(term, 1);
            let query = Query::new(term, true);
            let run = |label: &str, f: &dyn Fn(&str) -> bool| {
                let t = std::time::Instant::now();
                let n = names.iter().filter(|s| f(s)).count();
                println!("{term} {label}: {n} in {:?}", t.elapsed());
                n
            };
            assert_eq!(
                run("contains", &|s| s.contains(term)),
                run("rocket literal", &|s| !exact
                    .find_iter(s.as_bytes())
                    .is_empty())
            );
            assert_eq!(
                run("filtered", &|s| query.rank(s, false).is_some()),
                run("rocket fuzzy", &|s| !fuzzy
                    .find_iter(s.as_bytes())
                    .is_empty())
            );
        }
    }
}
