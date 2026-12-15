from pathlib import Path
import re,sys
app=Path("Assets/BoguIde")
labels=set("●…→▼▲★▶◀〇○×✓·—←↑↓≤≥≠∞│《》‘’“”「」【】！？：，。；（）《》波咕清除计划未保存编译器智能指针字符输入中文测试错误终端代码档案资源管理器首尾漏印")
for f in list(app.rglob("*.cs"))+[app/"Config/StampBatch.asset"]:
    if 'Tests' in f.parts:continue
    data=f.read_text()
    data=re.sub(r"\\u([0-9a-fA-F]{4})",lambda m:chr(int(m[1],16)),data)
    labels.update(c for c in data if ord(c)>126 and ord(c)<65536 and not 0xd800<=ord(c)<=0xf8ff and ord(c)!=0x2b21)
print("Workspace characters",len(labels),file=sys.stderr)
order=list(sorted(labels))
for high in range(0xb0,0xf8):
    for low in range(0xa1,0xff):
        ch=bytes([high,low]).decode("gb2312","ignore")
        if ch and ch not in labels: order.append(ch)
for c in order:print(ord(c))
