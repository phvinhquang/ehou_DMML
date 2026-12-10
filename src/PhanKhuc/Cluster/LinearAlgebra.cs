namespace PhanKhuc.Cluster;

public static class LinearAlgebra
{
    public static double SquaredDistance(double[] a, double[] b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            var d = a[i] - b[i];
            sum += d * d;
        }
        return sum;
    }

    /// <summary>Phân tích Cholesky A = L·Lᵀ; ném lỗi nếu ma trận không xác định dương.</summary>
    public static double[][] Cholesky(double[][] a)
    {
        var n = a.Length;
        var l = Zero(n, n);
        for (var i = 0; i < n; i++)
        for (var j = 0; j <= i; j++)
        {
            var sum = a[i][j];
            for (var k = 0; k < j; k++) sum -= l[i][k] * l[j][k];
            if (i == j)
            {
                if (sum <= 0) throw new InvalidOperationException("Ma trận hiệp phương sai không xác định dương.");
                l[i][i] = Math.Sqrt(sum);
            }
            else l[i][j] = sum / l[j][j];
        }
        return l;
    }

    /// <summary>Trị riêng và véc tơ riêng của ma trận đối xứng bằng phép quay Jacobi, xếp giảm dần.</summary>
    public static (double[] Values, double[][] Vectors) Eigen(double[][] matrix)
    {
        var n = matrix.Length;
        var a = matrix.Select(r => (double[])r.Clone()).ToArray();
        var v = Zero(n, n);
        for (var i = 0; i < n; i++) v[i][i] = 1;
        for (var sweep = 0; sweep < 100; sweep++)
        {
            var off = 0.0;
            for (var p = 0; p < n; p++)
            for (var q = p + 1; q < n; q++) off += a[p][q] * a[p][q];
            if (off < 1e-20) break;
            for (var p = 0; p < n; p++)
            for (var q = p + 1; q < n; q++)
            {
                if (Math.Abs(a[p][q]) < 1e-15) continue;
                var theta = (a[q][q] - a[p][p]) / (2 * a[p][q]);
                var t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                var c = 1 / Math.Sqrt(t * t + 1);
                var s = t * c;
                for (var k = 0; k < n; k++)
                {
                    var akp = a[k][p];
                    var akq = a[k][q];
                    a[k][p] = c * akp - s * akq;
                    a[k][q] = s * akp + c * akq;
                }
                for (var k = 0; k < n; k++)
                {
                    var apk = a[p][k];
                    var aqk = a[q][k];
                    a[p][k] = c * apk - s * aqk;
                    a[q][k] = s * apk + c * aqk;
                    var vkp = v[k][p];
                    var vkq = v[k][q];
                    v[k][p] = c * vkp - s * vkq;
                    v[k][q] = s * vkp + c * vkq;
                }
            }
        }
        var order = Enumerable.Range(0, n).OrderByDescending(i => a[i][i]).ToArray();
        return (order.Select(i => a[i][i]).ToArray(), order.Select(i => Enumerable.Range(0, n).Select(r => v[r][i]).ToArray()).ToArray());
    }

    /// <summary>Giải hệ tuyến tính đối xứng xác định dương.</summary>
    public static double[] Solve(double[][] a, double[] b)
    {
        var l = Cholesky(a);
        var n = b.Length;
        var y = new double[n];
        for (var i = 0; i < n; i++)
        {
            var s = b[i];
            for (var k = 0; k < i; k++) s -= l[i][k] * y[k];
            y[i] = s / l[i][i];
        }
        var x = new double[n];
        for (var i = n - 1; i >= 0; i--)
        {
            var s = y[i];
            for (var k = i + 1; k < n; k++) s -= l[k][i] * x[k];
            x[i] = s / l[i][i];
        }
        return x;
    }

    public static double[][] Zero(int rows, int columns) => Enumerable.Range(0, rows).Select(_ => new double[columns]).ToArray();
}
