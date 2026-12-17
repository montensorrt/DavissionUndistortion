using OpenCvSharp;

namespace Undistortion.Pipe.Verify;

public sealed record ImageDiff(
    long DiffPixels,
    int MaxAbsDiff,
    long CountGe2,
    double Mae,
    double? PsnrDb)
{
    public bool ExactMatch => MaxAbsDiff == 0 && DiffPixels == 0;
}

public static class ImageComparer
{
    public static ImageDiff Compare(Mat a, Mat b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Type() != MatType.CV_8UC1 || b.Type() != MatType.CV_8UC1 || a.Size() != b.Size())
            throw new ArgumentException("Compare 只接受同尺寸 CV_8UC1 图像");

        using var diff = new Mat();
        Cv2.Absdiff(a, b, diff);
        long nonzero = Cv2.CountNonZero(diff);
        Cv2.MinMaxLoc(diff, out _, out double max);
        double mae = Cv2.Mean(diff).Val0;

        using var mask = new Mat();
        Cv2.Threshold(diff, mask, 1, 255, ThresholdTypes.Binary);
        long ge2 = Cv2.CountNonZero(mask);

        using var diff32 = new Mat();
        diff.ConvertTo(diff32, MatType.CV_32F);
        using var squared = new Mat();
        Cv2.Multiply(diff32, diff32, squared);
        double mse = Cv2.Mean(squared).Val0;
        double? psnr = mse <= 0 ? null : 10.0 * Math.Log10(255.0 * 255.0 / mse);
        return new ImageDiff(nonzero, (int)max, ge2, mae, psnr);
    }
}
