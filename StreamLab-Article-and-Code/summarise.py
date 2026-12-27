import csv, statistics as stats, sys
from collections import defaultdict
data=defaultdict(list)
for row in csv.DictReader(open(sys.argv[1] if len(sys.argv)>1 else 'serial.csv', newline='')):
    key=tuple(row[x] for x in ['shape','updates','json_bytes','concat_payload_bytes','source','policy'])
    data[key].append(int(row['allocated_bytes'])/int(row['responses']))
with open(sys.argv[2] if len(sys.argv)>2 else 'medians.csv','w',newline='') as f:
    out=csv.writer(f)
    out.writerow(['shape','updates','json_bytes','concat_payload_bytes','source','policy','median_bytes','min_bytes','max_bytes'])
    for k,v in data.items():
        assert len(v)==5
        out.writerow([*k,stats.median(v),min(v),max(v)])
    assert len(data)==144
for key,v in data.items():
    if key[5]=='Concat':
        print('%s/%s %s %s | payload %s |'% (key[0],key[1],key[4],key[2],key[3]),' '.join('%s=%s'%(k[5],stats.median(vals)) for k,vals in data.items() if k[:5]==key[:5]))
