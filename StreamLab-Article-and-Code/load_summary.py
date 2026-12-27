from pathlib import Path
import csv,statistics,sys
folder=Path(sys.argv[1]) if len(sys.argv)>1 else Path('runs')
modes=['Concat','Every','Batch32','Once','Delta','Framework']
keys=['bytes','gen0','gen1','gen2','pause_ms','elapsed_ms']
with (folder/'summary.csv').open('w',newline='') as f:
    out=csv.writer(f)
    out.writerow(['policy',*['median_'+k for k in keys],'min_pause_ms','max_pause_ms'])
    for mode in modes:
        items=[]
        for i in range(1,6):
            with (folder/f'{mode}-{i}.csv').open() as stream:
                row,=list(csv.DictReader(stream))
            assert row['policy']==mode and row['responses']=='256'
            items.append(row)
        values=[[float(row[k]) for row in items] for k in keys]
        med=[statistics.median(v) for v in values]
        out.writerow([mode,*med,min(values[-2]),max(values[-2])])
        print(mode,round(med[0]/1048576,2),med[1:5],min(values[-2]),max(values[-2]))
