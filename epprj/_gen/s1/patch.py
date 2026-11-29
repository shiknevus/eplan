s=open('interp.cs',encoding='utf-8').read()
s=s.replace('''                    default: throw''','''                    case "RMG": {
                        int n=0;
                        foreach (Placement pl in page.AllPlacements) {
                            if (pl is Text || pl is Eplan.EplApi.DataModel.Graphics.Rectangle || pl is Line) { pl.LockObject(); pl.Remove(); n++; }
                        }
                        log.Append("RMG " + n + "; "); break; }
                    default: throw''',1)
s=s.replace('__OPS__',r'D:\work\epprj\_gen\ops.txt')
open('interp.cs','w',encoding='utf-8').write(s)
