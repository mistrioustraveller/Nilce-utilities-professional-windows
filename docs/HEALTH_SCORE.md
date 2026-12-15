# How NILCE calculates scores

Scores are weighted averages of measurable criteria. A criterion that cannot be measured on a computer
(missing sensor, no permission, feature not present) is **excluded and listed as Unavailable**; its value is
never assumed. If less than half of the total weight could be measured the score is labelled "limited data",
and if nothing could be measured no score is shown.

## System health (0-100)

| Criterion | Weight | Scoring |
|---|---|---|
| Physical disk health (Windows Storage, `MSFT_PhysicalDisk`) | 25 | Healthy 100, Warning 40, Unhealthy 0 |
| System drive free space | 20 | >=20% free 100, >=10% 70, >=5% 35, else 0 |
| Real-time malware protection (Microsoft Defender) | 20 | On 100, off 0 |
| Windows Firewall profiles | 15 | 3 of 3 on 100, partial 50, none 0 |
| Malware definition age | 10 | <=2 days 100, <=7 days 60, else 20 |
| Pending restart | 10 | None 100, pending 60 |

## Performance (0-100)

Separate from health, so an idle but nearly full or misconfigured computer is not scored as "perfect".

| Criterion | Weight | Scoring |
|---|---|---|
| CPU load (30-sample average) | 35 | <50% 100, <80% 70, <95% 40, else 10 |
| Memory pressure | 35 | <70% used 100, <85% 70, <95% 40, else 10 |
| System drive free space | 15 | as above |
| Startup programs | 15 | <=10 100, <=20 70, <=35 40, else 20 |

The thresholds are heuristics chosen by NILCE and are covered by unit tests. They are not an industry standard.
