// 构建游戏的双倍密度字表。读取两种等宽点阵和简体中文字形，不调用系统字库。
#include <ft2build.h>
#include FT_FREETYPE_H
#include <cstdio>
#include <cstdlib>
#include <cstdint>
#include <iostream>
#include <algorithm>

using namespace std;
static FT_Library lib;
static int glyphCount;
static void require(bool ok){if(!ok){cerr<<"Invalid font data\n";exit(1);}}
static FT_Face face(const char* path,int px){
    FT_Face f;
    require(!FT_New_Face(lib,path,0,&f));
    require(!FT_Set_Pixel_Sizes(f,0,px));
    return f;
}
static void writeByte(int v){putchar(v&255);}
static void glyph(FT_Face f,int cp,int style,int cell,int baseline){
    if(!FT_Get_Char_Index(f,cp)){cerr<<"Missing U+"<<hex<<cp<<dec<<"\n";return;}
    require(!FT_Load_Char(f,cp,FT_LOAD_RENDER|FT_LOAD_TARGET_MONO|FT_LOAD_MONOCHROME));
    FT_GlyphSlot g=f->glyph;
    FT_Bitmap b=g->bitmap;
    require(b.pixel_mode==FT_PIXEL_MODE_MONO && b.width<=32 && b.rows<=40);
    int x0=32,x1=0,y0=40,y1=0;
    uint32_t rows[40]={};
    for(int y=0;y<(int)b.rows;y++)
        for(int x=0;x<(int)b.width;x++)
            if(b.buffer[y*b.pitch+x/8]&(128>>(x%8))){
                rows[y]|=1u<<x;
                x0=min(x0,x);x1=max(x1,x+1);
                y0=min(y0,y);y1=max(y1,y+1);
            }
    if(x0>=x1)return;
    int left=(cell-(int)(g->advance.x>>6))/2+g->bitmap_left+x0;
    int top=baseline-g->bitmap_top+y0;
    writeByte(cp);writeByte(cp>>8);writeByte(style);writeByte(x1-x0);writeByte(left);writeByte(top);writeByte(y1-y0);
    for(int y=y0;y<y1;y++)
        for(int k=0;k<4;k++)writeByte((rows[y]>>x0)>>(8*k));
    glyphCount++;
}
int main(){
    require(!FT_Init_FreeType(&lib));
    auto n=face("ter-u32n.bdf",32),s=face("ter-u28b.bdf",28),b=face("ter-u32b.bdf",32);
    auto code=face("JetBrainsMono-Medium.ttf",33);
    auto han=face("NotoSansSC-Medium.otf",28);
    for(int c=33;c<=126;c++){
        glyph(n,c,0,18,10);glyph(s,c,1,16,9);
        glyph(b,c,2,20,10);glyph(code,c,3,20,12);
    }
    int cp;
    while(glyphCount<4095 && cin>>cp)glyph(han,cp,4,32,10);
    cerr<<"Packed "<<glyphCount<<" glyphs\n";
    FT_Done_FreeType(lib);
}
