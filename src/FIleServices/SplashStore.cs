/*
	This file is part of NKK.

	NKK is free software: you can redistribute it and/or modify it under the
	terms of the GNU Affero General Public License as published by the Free
	Software Foundation, either version 3 of the License, or (at your option)
	any later version.

	NKK is distributed in the hope that it will be useful, but WITHOUT ANY
	WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
	FOR A PARTICULAR PURPOSE. See the GNU Affero General Public License for
	more details.

	You should have received a copy of the GNU Affero General Public License
	along with NKK. If not, see <http://www.gnu.org/licenses/>.
*/

namespace NKK.FileServices;

public class SplashStore {
	private readonly List<String> _splashes = new();

	public String GetSplash() {
		// TODO silly things for dates/events like minecraft
		
		if (this._splashes.Count == 0)
			return "missingno";
		
		return this._splashes.RandomElement();
	}

	public void Set(IEnumerable<String> splashes) {
		this._splashes.Clear();
		this._splashes.AddRange(
			splashes.Where(s => s.GetJavaHashCode() != 1827663260)
		);
	}
}