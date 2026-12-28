# Common English words

`common-words.txt` is third-party data: ordinary English words from SCOWL. The gate of a translated headline takes none of them as
a name. The director reads the file at start-up from the folder beside the program; it is never compiled in. The other files of
this folder are project files.

| | |
|---|---|
| Upstream | SCOWL (Spell Checker Oriented Word Lists) 2020.12.07, http://wordlist.aspell.net/, archive https://downloads.sourceforge.net/wordlist/scowl-2020.12.07.tar.gz |
| SHA-256 of the archive (not committed) | `5587667caa20c4891390c2d42dbb4d5c4c3f41bee77af1457ece3ba23fb859cc` |
| SHA-256 of `common-words.txt` | `cf0e91bd662a47ec139a5953ce031dad2f9c1134e4ada765453e430e26e8ada0` |
| Licence | the notices in `LICENSES/LicenseRef-SCOWL.txt` |

## Changes

- The lists `english-words` and `american-words` of the sizes 10, 20 and 35 are one sorted list without repeats: 39,081 words.
- Only words of the letters a to z are left, so forms with an apostrophe are out.
- 16 words are out, because a headline that has one with a capital letter almost always means the place or the organisation: `anchorage`,
  `bologna`, `china`, `corning`, `ford`, `guinea`, `nestle`, `oracle`, `orient`, `pentagon`, `phoenix`, `saga`, `sears`, `turkey`,
  `twitter`, `wellington`. A name that is also an ordinary word of headlines (`apple`, `march`, `pacific`) stays.
- A comment is the first line; four titles of persons (`mr`, `mrs`, `ms`, `dr`) and `prefectural` are at the end.

## Command

In the folder `final/` of the archive; it gives the words between the comment and the titles:

```sh
cat english-words.{10,20,35} american-words.{10,20,35} | grep -E '^[a-z]+$' |
  grep -vxE 'anchorage|bologna|china|corning|ford|guinea|nestle|oracle|orient|pentagon|phoenix|saga|sears|turkey|twitter|wellington' |
  LC_ALL=C sort -u
```
