namespace PsyPath.UI;

internal sealed class ShoreFoam : GraphicsView
{
    public ShoreFoam(string image)
    {
        InputTransparent = true;
        // Нижний контур альфа-канала спрайтов с шагом в 1/24 ширины изображения.
        Drawable = image switch
        {
            "astral" => new Foam(1, 2, [.553f, .624f, .667f, .721f, .765f, .786f, .828f, .842f, .852f, .898f, .927f, .886f, .847f, .871f, .850f, .816f, .813f, .786f, .755f, .714f, .665f, .602f]),
            "night" => new Foam(452f / 455, 2, [.673f, .719f, .782f, .804f, .835f, .844f, .857f, .881f, .899f, .910f, .916f, .919f, .919f, .914f, .905f, .886f, .859f, .848f, .833f, .778f, .725f]),
            "jungle" => new Foam(440f / 444, 1, [.705f, .732f, .770f, .833f, .856f, .881f, .901f, .903f, .937f, .944f, .941f, .923f, .944f, .948f, .946f, .939f, .921f, .885f, .874f, .815f, .802f, .750f, .658f]),
            "reason" => new Foam(440f / 445, 1, [.539f, .721f, .798f, .825f, .836f, .861f, .879f, .901f, .901f, .901f, .915f, .910f, .906f, .899f, .867f, .861f, .847f, .827f, .811f, .755f, .737f, .703f]),
            _ => null
        };
    }

    sealed class Foam(float aspect, int start, float[] shore) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF area)
        {
            // Повторяем AspectFit цветного и серого спрайтов.
            float height = MathF.Min(area.Height, area.Width / aspect);
            float width = height * aspect;
            float left = area.X + (area.Width - width) / 2;
            float top = area.Y + (area.Height - height) / 2;
            float unit = MathF.Min(width, height);
            var bank = new PathF();
            var wave = new PathF();
            PointF Sample(int index) => new(left + width * (start + index) / 24f,
                top + height * shore[index]);
            var first = Sample(1);
            bank.MoveTo(first.X, first.Y + unit * .012f);
            wave.MoveTo(first.X, first.Y + unit * .029f);
            for (int i = 2; i < shore.Length - 1; i++)
            {
                var previous = Sample(i - 1);
                var point = Sample(i);
                float x = (previous.X + point.X) / 2;
                float y = (previous.Y + point.Y) / 2;
                bank.QuadTo(previous.X, previous.Y + unit * .012f, x, y + unit * .012f);
                wave.QuadTo(previous.X, previous.Y + unit * .029f, x, y + unit * .029f);
                if (i % 3 == 0)
                {
                    canvas.FillColor = Colors.White.WithAlpha(.52f);
                    canvas.FillCircle(x, y + unit * .044f, unit * .008f);
                }
            }
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeColor = Colors.White.WithAlpha(.48f);
            canvas.StrokeSize = unit * .024f;
            canvas.DrawPath(wave);
            canvas.StrokeColor = Colors.White.WithAlpha(.90f);
            canvas.StrokeSize = unit * .026f;
            canvas.DrawPath(bank);
        }
    }
}
